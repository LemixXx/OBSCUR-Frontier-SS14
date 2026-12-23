using Robust.Shared.Serialization;

namespace Content.Shared.Salvage;

[Serializable, NetSerializable]
public enum DifficultyRating : byte
{
    Minimal,
    Minor,
    Moderate,
    Hazardous,
    Extreme,
}
