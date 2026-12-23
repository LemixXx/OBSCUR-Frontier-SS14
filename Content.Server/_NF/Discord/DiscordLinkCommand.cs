using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Shared.Administration;
using Content.Shared._NF.CCVar;
using Robust.Shared.Asynchronous;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.Network;

namespace Content.Server._NF.Discord;

/// <summary>
///     Lets a player optionally bind their Discord account to their game account
///     with a one-time code issued by the Discord bot (console command: <c>link &lt;code&gt;</c>).
///     Playing without a linked Discord account remains allowed.
/// </summary>
[AnyCommand]
public sealed partial class DiscordLinkCommand : IConsoleCommand
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private ITaskManager _taskManager = default!;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    // Игроки, у которых уже есть незавершённый запрос привязки: защита от спама параллельными запросами.
    private static readonly ConcurrentDictionary<NetUserId, bool> InFlight = new();

    public string Command => "link";
    public string Description => "Привязывает ваш Discord-аккаунт к игровому аккаунту по коду из Discord. Привязка необязательна.";
    public string Help => "Использование: link <код из Discord>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player == null)
        {
            shell.WriteLine("Команда доступна только в игре.");
            return;
        }

        if (args.Length == 0)
        {
            shell.WriteLine("Использование: link <код из Discord>");
            return;
        }

        // Код мог быть введён с пробелами/дефисами или несколькими аргументами
        // (например, "link ABC 234" или "link ABC-234") — склеиваем всё и оставляем только буквы/цифры.
        var codeBuilder = new StringBuilder();
        foreach (var arg in args)
        {
            foreach (var ch in arg)
            {
                if (char.IsLetterOrDigit(ch))
                    codeBuilder.Append(char.ToUpperInvariant(ch));
            }
        }

        var code = codeBuilder.ToString();
        if (code.Length == 0)
        {
            shell.WriteLine("Использование: link <код из Discord>");
            return;
        }

        var apiUrl = _configurationManager.GetCVar(NFCCVars.DiscordLinkApiUrl);
        var secret = _configurationManager.GetCVar(NFCCVars.DiscordLinkApiSecret);
        if (string.IsNullOrWhiteSpace(apiUrl) || string.IsNullOrWhiteSpace(secret))
        {
            shell.WriteLine("Привязка Discord отключена на этом сервере.");
            return;
        }

        var netUserId = shell.Player.UserId;
        var userId = netUserId.UserId.ToString();
        var username = shell.Player.Name;
        var requestUrl = $"{apiUrl.TrimEnd('/')}/api/link/claim";

        if (!InFlight.TryAdd(netUserId, true))
        {
            shell.WriteLine("Запрос уже отправляется, подождите…");
            return;
        }

        // Выполняем HTTP-запрос в фоне, чтобы не блокировать основной поток;
        // ответ игроку пишем обратно на главном потоке.
        _ = Task.Run(async () =>
        {
            try
            {
                var message = await SendClaimAsync(requestUrl, secret, code, userId, username).ConfigureAwait(false);
                _taskManager.RunOnMainThread(() =>
                {
                    try
                    {
                        shell.WriteLine(message);
                    }
                    catch (Exception)
                    {
                        // Игрок мог отключиться, пока выполнялся запрос; не роняем главный поток.
                    }
                });
            }
            finally
            {
                InFlight.TryRemove(netUserId, out _);
            }
        });
    }

    private static async Task<string> SendClaimAsync(string requestUrl, string secret, string code, string userId, string username)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl);
            request.Headers.Add("X-Api-Secret", secret);

            var body = JsonSerializer.Serialize(new
            {
                code,
                userId,
                username,
            });
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(request).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

            return ParseResponse(response, text);
        }
        catch (TaskCanceledException)
        {
            return "Превышено время ожидания сервиса привязки Discord. Попробуйте позже.";
        }
        catch (OperationCanceledException)
        {
            return "Превышено время ожидания сервиса привязки Discord. Попробуйте позже.";
        }
        catch (HttpRequestException)
        {
            return "Сервис привязки Discord недоступен. Попробуйте позже.";
        }
        catch (Exception)
        {
            return "Не удалось привязать Discord. Попробуйте позже.";
        }
    }

    private static string ParseResponse(HttpResponseMessage response, string text)
    {
        string? discordTag = null;
        string? errorMessage = null;
        var ok = false;

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            if (root.TryGetProperty("ok", out var okElement))
                ok = okElement.ValueKind == JsonValueKind.True;

            if (root.TryGetProperty("discordTag", out var tagElement) && tagElement.ValueKind == JsonValueKind.String)
                discordTag = tagElement.GetString();

            if (root.TryGetProperty("message", out var messageElement) && messageElement.ValueKind == JsonValueKind.String)
                errorMessage = messageElement.GetString();
        }
        catch (JsonException)
        {
            // Невалидный JSON в ответе — падаем в обработку по статус-коду ниже.
        }

        if (response.IsSuccessStatusCode && ok)
            return string.IsNullOrWhiteSpace(discordTag)
                ? "Discord успешно привязан."
                : $"Discord успешно привязан: {discordTag}";

        if (!string.IsNullOrWhiteSpace(errorMessage))
            return errorMessage;

        return (int)response.StatusCode switch
        {
            400 => "Неверный или просроченный код. Запросите новый код в Discord.",
            401 => "Сервис привязки Discord отклонил запрос (неверный секрет). Обратитесь к администратору.",
            409 => "Этот код уже использован или Discord-аккаунт уже привязан.",
            _ => "Не удалось привязать Discord. Попробуйте позже.",
        };
    }
}
