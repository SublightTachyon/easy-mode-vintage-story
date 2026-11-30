using System.Globalization;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;

namespace WorldTuning;

public sealed partial class WorldTuningSystem
{
    private Dictionary<string, WorldOption> worldOptions = new(StringComparer.OrdinalIgnoreCase);
    private WorldOptionsDialog? optionsDialog;

    private void RegisterOptionsCommands(IChatCommand command, CommandArgumentParsers parsers)
    {
        command.BeginSubCommand("menu")
            .WithDescription("Open the world settings editor.")
            .HandleWith(OpenOptions)
            .EndSubCommand()
            .BeginSubCommand("options")
            .WithDescription("List Customize options and their command keys by category.")
            .WithArgs(parsers.OptionalWord("category"))
            .HandleWith(ListOptions)
            .EndSubCommand()
            .BeginSubCommand("config")
            .WithDescription("Read or change a Customize option in this save.")
            .WithArgs(parsers.Word("setting"), parsers.OptionalAll("value"))
            .WithExamples("/worldtuning config deathPunishment", "/worldtuning config deathPunishment keep")
            .HandleWith(ConfigOption)
            .EndSubCommand();
    }

    private TextCommandResult OpenOptions(TextCommandCallingArgs args)
    {
        if (args.Caller.Player is not IServerPlayer player)
            return TextCommandResult.Error("Open the menu in game. The console can use /worldtuning options and /worldtuning config.");
        SendSnapshot(player, open: true);
        return TextCommandResult.Success();
    }

    private TextCommandResult ListOptions(TextCommandCallingArgs args)
    {
        var categories = ReadOptions().GroupBy(option => option.Category).ToArray();
        if (args.Parsers[0].IsMissing)
            return TextCommandResult.Success("Use /worldtuning options <category>. Categories: " +
                string.Join(", ", categories.Select(group => group.Key)));

        var selected = categories.FirstOrDefault(group => group.Key.Equals((string)args[0], StringComparison.OrdinalIgnoreCase));
        if (selected is null) return TextCommandResult.Error("Unknown category. Use /worldtuning options to list categories.");
        return TextCommandResult.Success(string.Join(", ", selected.Select(option =>
            option.Key + (option.LockReason.Length == 0 ? "" : " (read-only)"))));
    }

    private TextCommandResult ConfigOption(TextCommandCallingArgs args)
    {
        var key = (string)args[0];
        if (!args.Parsers[1].IsMissing) return ChangeOption(key, ((string)args[1]).Trim(), args.Caller.Player as IServerPlayer);

        var option = ReadOptions().FirstOrDefault(entry => entry.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (option is null) return TextCommandResult.Error("Unknown setting. Use /worldtuning options to find its key.");
        string hint = option.LockReason.Length > 0 ? option.LockReason
            : option.Choices.Length == 0 ? option.Hint
            : "Choices: " + string.Join(", ", option.Choices);
        return TextCommandResult.Success($"{option.Key} = {option.Value}. {hint}".TrimEnd());
    }

    private TextCommandResult ChangeOption(string key, string value, IServerPlayer? caller)
    {
        if (serverApi is not { } api) return TextCommandResult.Error("The world is shutting down.");
        var multiplierKey = Keys.FirstOrDefault(current => current.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (multiplierKey is not null)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var multiplier))
                return TextCommandResult.Error("Enter a numeric multiplier, such as 1.5.");
            return SetMultiplier(multiplierKey, multiplier);
        }

        if (!worldOptions.TryGetValue(key, out var option))
            return TextCommandResult.Error(key is "worldSeed" or "worldHeight" ? WorldOption.CreationOnly
                : "Unknown setting. Use /worldtuning options to find its key.");
        var config = api.World.Config;
        if (option.Change(config, value) is { } error) return TextCommandResult.Error(error);

        if (option.Key == WorldOption.PlayerHealthKey)
        {
            config.SetBool(WorldOption.PlayerHealthOverride, true);
            foreach (var player in api.World.AllOnlinePlayers) ApplyHealth(player.Entity);
            return TextCommandResult.Success($"{option.Key} is now {value}. Applied to existing players.");
        }
        if (option.Key == WorldOption.GraceTimerKey)
        {
            // The spawner reads the saved end date when it initializes an existing world.
            double endDay = api.World.Calendar.TotalDays + int.Parse(value, CultureInfo.InvariantCulture);
            api.WorldManager.SaveGame.StoreData("graceTimeUntilTotalDays", endDay);
            return TextCommandResult.Success("Spawn grace period saved. Reload the world to apply.");
        }
        if (option.Key == WorldOption.GameModeKey)
        {
            config.SetBool(WorldOption.GameModeOverride, true);
            if (!api.Server.IsDedicated && caller is not null)
            {
                ApplyDefaultGameMode(caller);
                return TextCommandResult.Success($"Game mode is now {value} for you and for new players.");
            }
            return TextCommandResult.Success($"Game mode is now {value} for new players.");
        }

        return TextCommandResult.Success($"{option.Key} saved as {option.ReadValue(config)}. Reload the world to apply.");
    }

    private float? ReadPlayerBaseHealth()
    {
        if (serverApi?.World.Config is not { } config || !config.GetBool(WorldOption.PlayerHealthOverride))
            return null;
        return float.TryParse(config.GetString(WorldOption.PlayerHealthKey), NumberStyles.Float,
            CultureInfo.InvariantCulture, out float health) && float.IsFinite(health) && health > 0 ? health : null;
    }

    private void ApplyDefaultGameMode(IServerPlayer player)
    {
        if (serverApi?.World.Config is not { } config || !config.GetBool(WorldOption.GameModeOverride)) return;
        var mode = config.GetString(WorldOption.GameModeKey) == "creative" ? EnumGameMode.Creative : EnumGameMode.Survival;
        var data = player.WorldData;
        if (data.CurrentGameMode == mode) return;
        data.CurrentGameMode = mode;
        if (mode == EnumGameMode.Survival)
        {
            data.FreeMove = false;
            data.NoClip = false;
        }
        player.BroadcastPlayerData();
    }

    private IEnumerable<OptionState> ReadOptions()
    {
        if (serverApi is not { } api) yield break;
        yield return Multiplier("tool-speed", values.ToolSpeed);
        yield return Multiplier("player-hardiness", values.PlayerHealth);
        yield return Multiplier("enemy-damage", values.EnemyDamage);
        yield return Multiplier("enemy-health", values.EnemyHealth);
        foreach (var option in worldOptions.Values)
            yield return option.Read(api.World.Config);
        if (!worldOptions.ContainsKey("worldSeed"))
            yield return CreationValue("worldSeed", api.WorldManager.Seed);
        if (!worldOptions.ContainsKey("worldHeight"))
            yield return CreationValue("worldHeight", api.World.BlockAccessor.MapSizeY);
    }

    private static OptionState Multiplier(string key, float value) => new()
    {
        Key = key,
        Category = WorldOption.Multipliers,
        Value = value.ToString("g", CultureInfo.InvariantCulture),
        Hint = FormattableString.Invariant($"Allowed range: {(key == "enemy-damage" ? 0 : 0.1f):g} to {TuningValues.Max:g}."),
    };

    private static OptionState CreationValue(string key, int value) => new()
    {
        Key = key,
        Category = WorldOption.Generation,
        Value = value.ToString(CultureInfo.InvariantCulture),
        LockReason = WorldOption.CreationOnly,
    };

    private void ReceiveChanges(IServerPlayer player, WorldOptionsApply request)
    {
        if (serverApi is null || !player.HasPrivilege(Privilege.controlserver)) return;
        if (ValidateChanges(request.Changes) is { } error)
        {
            SendSnapshot(player, open: false, error);
            return;
        }

        foreach (var change in request.Changes)
            ChangeOption(change.Key, change.Value, player);
        bool needsReload = request.Changes.Any(change => worldOptions.TryGetValue(change.Key, out var option) &&
            option.Key is not (WorldOption.PlayerHealthKey or WorldOption.GameModeKey));
        string message = request.Changes.Length == 0 ? "No world settings changed."
            : needsReload ? "World settings saved. Reload the world to apply."
            : "World settings saved and applied.";
        SendSnapshot(player, open: false, message);
    }

    private string? ValidateChanges(WorldOptionChange[] changes)
    {
        if (changes.Length > worldOptions.Count + Keys.Length) return "Too many world settings.";
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var scratch = new TreeAttribute();
        foreach (var change in changes)
        {
            string key = change.Key;
            if (key.Length is 0 or > 128) return "Invalid world setting key.";
            if (!keys.Add(key)) return $"Duplicate setting: {key}.";
            if (Keys.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                float min = key.Equals("enemy-damage", StringComparison.OrdinalIgnoreCase) ? 0 : 0.1f;
                if (!float.TryParse(change.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ||
                    !TuningValues.Valid(value, min))
                    return FormattableString.Invariant($"{key}: choose a multiplier from {min} to {TuningValues.Max}.");
            }
            else
            {
                if (!worldOptions.TryGetValue(key, out var option)) return $"Unknown setting: {key}.";
                if (option.Change(scratch, change.Value) is { } invalid) return $"{option.Key}: {invalid}";
            }
        }
        return null;
    }

    private void SendSnapshot(IServerPlayer player, bool open, string? message = null)
    {
        serverChannel?.SendPacket(new WorldOptionsSnapshot
        {
            Open = open,
            Message = message ?? "",
            PlayStyle = open ? serverApi?.WorldManager.SaveGame.PlayStyle ?? "" : "",
            Options = open ? ReadOptions().ToArray() : []
        }, player);
    }

    private void ReceiveSnapshot(ICoreClientAPI api, IClientNetworkChannel channel, WorldOptionsSnapshot snapshot)
    {
        if (!ReferenceEquals(client, this)) return;
        if (!snapshot.Open)
        {
            if (snapshot.Message.Length != 0) api.ShowChatMessage(snapshot.Message);
            return;
        }
        if (snapshot.Options.Length == 0 || optionsDialog?.IsOpened() == true) return;

        try
        {
            optionsDialog = new WorldOptionsDialog(api, channel);
            optionsDialog.Open(snapshot);
        }
        catch (Exception error)
        {
            optionsDialog?.Dispose();
            optionsDialog = null;
            api.Logger.Error(error);
            api.ShowChatMessage("World Tuning could not open Customize. Use /worldtuning options and /worldtuning config.");
        }
    }
}
