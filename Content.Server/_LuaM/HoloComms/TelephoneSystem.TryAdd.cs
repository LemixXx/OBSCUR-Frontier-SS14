using Content.Shared.Telephone;

namespace Content.Server.Telephone;

/// <summary>
/// LuaM: links one more receiver to a call the source is already placing or holding,
/// <see cref="TelephoneCallOptions.ForceJoin"/> connects it right away if the receiver is in a call.
/// Unlike <see cref="CallTelephone"/>, a failure leaves the call of the source as it is.
/// Ported from Monolith-DS; the private TryCallTelephone already exists in this fork.
/// </summary>
public sealed partial class TelephoneSystem
{
    public bool TryAddTelephoneToCall(Entity<TelephoneComponent> source, Entity<TelephoneComponent> receiver, EntityUid user, TelephoneCallOptions? options = null)
    {
        return TryCallTelephone(source, receiver, user, options);
    }
}
