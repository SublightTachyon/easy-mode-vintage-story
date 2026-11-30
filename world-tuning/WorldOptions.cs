using System.Globalization;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace WorldTuning;

internal sealed record WorldOption(string Domain, WorldConfigurationAttribute Definition)
{
    internal const string Multipliers = "multipliers";
    internal const string Generation = "worldgen";
    internal const string GraceTimerKey = "graceTimer";
    internal const string GameModeKey = "gameMode";
    internal const string GameModeOverride = "worldtuning:apply-default-gamemode";
    internal const string PlayerHealthKey = "playerHealthPoints";
    internal const string PlayerHealthOverride = "worldtuning:apply-player-base-health";
    internal const string CreationOnly = "Set when the world is created.";
    internal const string GenerationOnly = "Controls world generation.";

    internal string Key => Definition.Code;
    internal string Category => Definition.Category ?? "other";
    internal string LockReason => Definition.OnlyDuringWorldCreate && Key != GraceTimerKey ? CreationOnly
        : Category == Generation && Key is not ("worldEdge" or "snowAccum") || Key == "loreContent"
            ? GenerationOnly : "";

    internal static Dictionary<string, WorldOption> Discover(IEnumerable<Mod> mods)
    {
        var options = new Dictionary<string, WorldOption>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in mods)
        {
            foreach (var definition in mod.WorldConfig?.WorldConfigAttributes ?? [])
            {
                if (definition.OnCustomizeScreen && !string.IsNullOrEmpty(definition.Code))
                    options.TryAdd(definition.Code, new WorldOption(mod.Info.ModID, definition));
            }
        }
        return options;
    }

    internal OptionState Read(ITreeAttribute config)
    {
        string[] choices = Definition.DataType == EnumDataType.Bool
            ? ["true", "false"] : Definition.Values ?? [];
        return new OptionState
        {
            Key = Key,
            Category = Category,
            Domain = Domain,
            Value = ReadValue(config),
            Choices = choices,
            ChoiceNames = Definition.DataType == EnumDataType.Bool ? ["Enabled", "Disabled"] : Definition.Names ?? [],
            LockReason = LockReason,
            Hint = Key switch
            {
                GameModeKey => "Changes your mode in single-player and sets the default for new players.",
                GraceTimerKey => "Starts a new grace period from the current in-game date after you reload.",
                _ => BoundHint()
            }
        };
    }

    internal string ReadValue(ITreeAttribute config)
    {
        object? value = config[Key]?.GetValue() ?? Definition.TypedDefault;
        if (Definition.DataType == EnumDataType.Bool && bool.TryParse(value?.ToString(), out var boolean))
            return boolean ? "true" : "false";
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }

    internal string? Change(ITreeAttribute config, string value)
    {
        if (LockReason.Length != 0) return LockReason;
        if (value.Length > 256) return "Enter a value of at most 256 characters.";

        switch (Definition.DataType)
        {
            case EnumDataType.Bool:
                if (!bool.TryParse(value, out var boolean)) return "Choose true or false.";
                config.SetBool(Key, boolean);
                break;
            case EnumDataType.IntInput:
            case EnumDataType.IntRange:
                if (!int.TryParse(value, CultureInfo.InvariantCulture, out var integer) || !InRange(integer))
                    return "Enter a whole number. " + BoundHint();
                config.SetInt(Key, integer);
                break;
            case EnumDataType.DoubleInput:
            case EnumDataType.DoubleRange:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                    !double.IsFinite(number) || !InRange(number))
                    return "Enter a valid number. " + BoundHint();
                config.SetDouble(Key, number);
                break;
            case EnumDataType.DropDown:
            case EnumDataType.StringRange:
                var choices = Definition.Values ?? [];
                if (!choices.Contains(value, StringComparer.Ordinal))
                    return "Choose one of: " + string.Join(", ", choices);
                config.SetString(Key, value);
                break;
            case EnumDataType.String:
                config.SetString(Key, value);
                break;
            default:
                return "This option uses an unsupported value type.";
        }
        return null;
    }

    private bool HasBounds => Definition.DataType is EnumDataType.IntRange or EnumDataType.DoubleRange ||
        Definition.Max > Definition.Min;

    private bool InRange(double value) => !HasBounds || value >= Definition.Min && value <= Definition.Max;

    private string BoundHint() => Definition.DataType is EnumDataType.IntInput or EnumDataType.DoubleInput
        or EnumDataType.IntRange or EnumDataType.DoubleRange && HasBounds
            ? FormattableString.Invariant($"Allowed range: {Definition.Min:g} to {Definition.Max:g}.") : "";
}

[ProtoContract]
public sealed class OptionState
{
    [ProtoMember(1)] public string Key { get; set; } = "";
    [ProtoMember(2)] public string Category { get; set; } = "";
    [ProtoMember(3)] public string Domain { get; set; } = "";
    [ProtoMember(4)] public string Value { get; set; } = "";
    [ProtoMember(5)] public string[] Choices { get; set; } = [];
    [ProtoMember(6)] public string[] ChoiceNames { get; set; } = [];
    [ProtoMember(7)] public string LockReason { get; set; } = "";
    [ProtoMember(8)] public string Hint { get; set; } = "";
}

[ProtoContract]
public sealed class WorldOptionsSnapshot
{
    [ProtoMember(1)] public OptionState[] Options { get; set; } = [];
    [ProtoMember(2)] public bool Open { get; set; }
    [ProtoMember(3)] public string Message { get; set; } = "";
    [ProtoMember(4)] public string PlayStyle { get; set; } = "";
}

[ProtoContract]
public sealed class WorldOptionChange
{
    [ProtoMember(1)] public string Key { get; set; } = "";
    [ProtoMember(2)] public string Value { get; set; } = "";
}

[ProtoContract]
public sealed class WorldOptionsApply
{
    [ProtoMember(1)] public WorldOptionChange[] Changes { get; set; } = [];
}
