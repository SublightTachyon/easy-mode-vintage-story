using HarmonyLib;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace WorldTuning;

public sealed partial class WorldTuningSystem : ModSystem
{
    internal const string Id = "worldtuning";
    private const string HealthMarker = "worldtuningHealthAdjusted";
    private static readonly object PatchLock = new();
    private static int patchUsers;
    private static volatile WorldTuningSystem? server;
    private static volatile WorldTuningSystem? client;

    private bool hasPatchLease;
    private ICoreServerAPI? serverApi;
    private IServerNetworkChannel? serverChannel;
    private volatile TuningValues values = TuningValues.Default;
    private volatile float clientToolSpeed = 1;
    private volatile HashSet<AssetLocation> enemyCodes = [];

    private static readonly string[] Keys = ["tool-speed", "player-hardiness", "enemy-damage", "enemy-health"];

    public override void Start(ICoreAPI api)
    {
        lock (PatchLock)
        {
            if (patchUsers == 0)
                new Harmony(Id).PatchAll(typeof(WorldTuningSystem).Assembly);
            patchUsers++;
            hasPatchLease = true;
        }
    }

    public override void AssetsFinalize(ICoreAPI api)
    {
        if (api.Side != EnumAppSide.Server) return;
        enemyCodes = api.World.EntityTypes
            .Where(type => EnemyRules.IsEnemy(type.Code, api.EntityTagRegistry.SlowEnumerateTagNames(type.Tags)))
            .Select(type => type.Code)
            .ToHashSet();
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        values = TuningValues.Load(api.World.Config);
        server = this;
        serverChannel = api.Network.RegisterChannel(Id)
            .RegisterMessageType<ToolSpeedPacket>()
            .RegisterMessageType<WorldOptionsSnapshot>()
            .RegisterMessageType<WorldOptionsApply>()
            .SetMessageHandler<WorldOptionsApply>((player, request) =>
                api.Event.EnqueueMainThreadTask(() => ReceiveChanges(player, request), "worldtuning-apply"));
        worldOptions = WorldOption.Discover(api.ModLoader.Mods);
        api.Event.OnEntitySpawn += ApplyHealth;
        api.Event.OnEntityLoaded += ApplyHealth;
        api.Event.PlayerNowPlaying += PlayerNowPlaying;
        api.Event.PlayerCreate += ApplyDefaultGameMode;
        api.Event.PlayerRespawn += PlayerRespawn;
        foreach (var entity in api.World.LoadedEntities.Values) ApplyHealth(entity);

        var parsers = api.ChatCommands.Parsers;
        var command = api.ChatCommands.Create("worldtuning")
            .RequiresPrivilege(Privilege.controlserver)
            .WithDescription("Edit gameplay options for the current world.")
            .HandleWith(Show)
            .BeginSubCommand("set")
                .WithDescription("Set tool-speed, player-hardiness, enemy-damage, or enemy-health.")
                .WithArgs(parsers.WordRange("setting", Keys), parsers.Float("multiplier"))
                .WithExamples("/worldtuning set tool-speed 2", "/worldtuning set enemy-damage 0.5")
                .HandleWith(Set)
            .EndSubCommand()
            .BeginSubCommand("reset")
                .WithDescription("Set all four multipliers back to 1.")
                .HandleWith(Reset)
            .EndSubCommand();
        RegisterOptionsCommands(command, parsers);
        api.Logger.Notification("[World Tuning] Loaded {0} enemy types and {1} Customize options. In game, use /worldtuning menu.",
            enemyCodes.Count, worldOptions.Count);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        client = this;
        var channel = api.Network.RegisterChannel(Id)
            .RegisterMessageType<ToolSpeedPacket>()
            .RegisterMessageType<WorldOptionsSnapshot>()
            .RegisterMessageType<WorldOptionsApply>()
            .SetMessageHandler<ToolSpeedPacket>(packet =>
            {
                if (TuningValues.Valid(packet.Speed, 0.1f)) clientToolSpeed = packet.Speed;
            });
        channel.SetMessageHandler<WorldOptionsSnapshot>(snapshot => api.Event.EnqueueMainThreadTask(
            () => ReceiveSnapshot(api, channel, snapshot), "worldtuning-menu"));
    }

    public override void Dispose()
    {
        optionsDialog?.TryClose();
        optionsDialog?.Dispose();
        optionsDialog = null;
        if (serverApi is { } api)
        {
            api.Event.OnEntitySpawn -= ApplyHealth;
            api.Event.OnEntityLoaded -= ApplyHealth;
            api.Event.PlayerNowPlaying -= PlayerNowPlaying;
            api.Event.PlayerCreate -= ApplyDefaultGameMode;
            api.Event.PlayerRespawn -= PlayerRespawn;
            serverApi = null;
        }
        if (ReferenceEquals(server, this)) server = null;
        if (ReferenceEquals(client, this)) client = null;
        lock (PatchLock)
        {
            if (!hasPatchLease) return;
            hasPatchLease = false;
            if (--patchUsers == 0) new Harmony(Id).UnpatchAll(Id);
        }
    }

    private TextCommandResult Show(TextCommandCallingArgs _) => TextCommandResult.Success(Describe());

    private TextCommandResult Set(TextCommandCallingArgs args) => SetMultiplier((string)args[0], (float)args[1]);

    private TextCommandResult SetMultiplier(string key, float multiplier)
    {
        float min = key == "enemy-damage" ? 0 : 0.1f;
        if (!TuningValues.Valid(multiplier, min))
            return TextCommandResult.Error(FormattableString.Invariant($"Choose a multiplier from {min} to {TuningValues.Max}."));

        var updated = key switch
        {
            "tool-speed" => values with { ToolSpeed = multiplier },
            "player-hardiness" => values with { PlayerHealth = multiplier },
            "enemy-damage" => values with { EnemyDamage = multiplier },
            "enemy-health" => values with { EnemyHealth = multiplier },
            _ => values
        };
        if (!UpdateSettings(updated)) return TextCommandResult.Error("The world is shutting down.");
        return TextCommandResult.Success(FormattableString.Invariant($"{key} is now {multiplier:g}x in this world."));
    }

    private TextCommandResult Reset(TextCommandCallingArgs _)
    {
        if (!UpdateSettings(TuningValues.Default)) return TextCommandResult.Error("The world is shutting down.");
        return TextCommandResult.Success("All World Tuning multipliers are back to 1x.");
    }

    private bool UpdateSettings(TuningValues updated)
    {
        if (serverApi is not { } api) return false;
        var previous = values;
        updated.Save(api.World.Config);
        values = updated;
        if (updated.ToolSpeed != previous.ToolSpeed)
            serverChannel?.BroadcastPacket(new ToolSpeedPacket { Speed = updated.ToolSpeed });
        if (updated.PlayerHealth != previous.PlayerHealth || updated.EnemyHealth != previous.EnemyHealth)
            foreach (var entity in api.World.LoadedEntities.Values) ApplyHealth(entity);
        return true;
    }

    private string Describe() => FormattableString.Invariant(
        $"World Tuning\ntool-speed: {values.ToolSpeed:g}x (breaking blocks with tools)\nplayer-hardiness: {values.PlayerHealth:g}x (maximum health)\nenemy-damage: {values.EnemyDamage:g}x\nenemy-health: {values.EnemyHealth:g}x\nOpen /worldtuning menu or list settings with /worldtuning options.");

    private void PlayerNowPlaying(IServerPlayer player)
    {
        ApplyHealth(player.Entity);
        serverChannel?.SendPacket(new ToolSpeedPacket { Speed = values.ToolSpeed }, player);
    }

    private void PlayerRespawn(IServerPlayer player) => ApplyHealth(player.Entity);

    private bool IsEnemy(Entity? entity) => entity is not EntityPlayer &&
        entity?.Code is { } code && enemyCodes.Contains(code);

    private void ApplyHealth(Entity entity)
    {
        if (!entity.Alive || entity.World.Side != EnumAppSide.Server) return;
        bool isPlayer = entity is EntityPlayer;
        var multiplier = isPlayer ? values.PlayerHealth : IsEnemy(entity) ? values.EnemyHealth : 1;
        float? playerBase = isPlayer ? ReadPlayerBaseHealth() : null;
        bool wasAdjusted = entity.WatchedAttributes.GetBool(HealthMarker);
        if ((multiplier == 1 && !wasAdjusted && playerBase is null) ||
            entity.GetBehavior<EntityBehaviorHealth>() is not { } health)
            return;
        if (multiplier == 1 && !wasAdjusted && health.BaseMaxHealth == playerBase) return;

        AdjustHealth(health, multiplier, playerBase);
        if (multiplier == 1)
            entity.WatchedAttributes.RemoveAttribute(HealthMarker);
        else if (!wasAdjusted)
            entity.WatchedAttributes.SetBool(HealthMarker, true);
    }

    internal static void AdjustHealth(EntityBehaviorHealth health, float multiplier, float? playerBase = null)
    {
        float current = health.Health;
        float previousMax = health.MaxHealth;
        health.SetMaxHealthModifiers(Id, 0);
        if (playerBase is float baseHealth && health.BaseMaxHealth != baseHealth)
            health.BaseMaxHealth = baseHealth;
        // A loaded entity may still have a persisted max that included our modifier.
        health.MarkDirty();

        float baseMax = health.MaxHealth;
        if (multiplier != 1)
        {
            float target = Math.Max(1, baseMax * multiplier);
            health.SetMaxHealthModifiers(Id, target - baseMax);
        }
        health.Health = previousMax > 0
            ? Math.Clamp(current / previousMax, 0, 1) * health.MaxHealth
            : health.MaxHealth;
    }

    internal static float ToolSpeedFor(Entity? entity) => entity?.World?.Side switch
    {
        EnumAppSide.Server => server?.values.ToolSpeed ?? 1,
        EnumAppSide.Client => client?.clientToolSpeed ?? 1,
        _ => 1
    };

    internal static float DamageFor(Entity victim, DamageSource source, float damage)
    {
        var tuning = server;
        if (tuning is null || victim.World?.Side != EnumAppSide.Server ||
            source.Type == EnumDamageType.Heal || damage <= 0 || tuning.values.EnemyDamage == 1)
            return damage;

        var attacker = source.GetCauseEntity();
        if (attacker is IProjectile projectile) attacker = projectile.FiredBy;
        return tuning.IsEnemy(attacker) ? damage * tuning.values.EnemyDamage : damage;
    }
}

internal sealed record TuningValues(float ToolSpeed, float PlayerHealth, float EnemyDamage, float EnemyHealth)
{
    internal const float Max = 20f;
    internal static readonly TuningValues Default = new(1, 1, 1, 1);
    internal static bool Valid(float value, float min) => float.IsFinite(value) && value >= min && value <= Max;

    internal static TuningValues Load(ITreeAttribute world) => new(
        Read(world, "tool-speed"), Read(world, "player-hardiness"), Read(world, "enemy-damage", 0), Read(world, "enemy-health"));

    private static float Read(ITreeAttribute world, string key, float min = 0.1f)
    {
        var value = world.GetFloat($"worldtuning:{key}", 1);
        return Valid(value, min) ? value : 1;
    }

    internal void Save(ITreeAttribute world)
    {
        world.SetFloat("worldtuning:tool-speed", ToolSpeed);
        world.SetFloat("worldtuning:player-hardiness", PlayerHealth);
        world.SetFloat("worldtuning:enemy-damage", EnemyDamage);
        world.SetFloat("worldtuning:enemy-health", EnemyHealth);
    }
}

internal static class EnemyRules
{
    private static readonly HashSet<string> HostileTags = ["rust-creature", "ferocious", "boss", "hostile", "enemy"];

    internal static bool IsEnemy(AssetLocation? code, IEnumerable<string> tags)
    {
        if (code is null || code.Path is "player" or "mechhelper") return false;
        if (code.Domain == "game")
        {
            if (code.Path.StartsWith("locust-", StringComparison.Ordinal))
                return !code.Path.EndsWith("-hacked", StringComparison.Ordinal);
            if (code.Path.StartsWith("bell-", StringComparison.Ordinal) ||
                code.Path.StartsWith("bellmini-", StringComparison.Ordinal))
                return true;
        }
        return tags.Any(HostileTags.Contains);
    }
}

[ProtoContract]
public sealed class ToolSpeedPacket
{
    [ProtoMember(1)]
    public float Speed { get; set; }
}

[HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetMiningSpeed),
    typeof(IItemStack), typeof(BlockSelection), typeof(Block), typeof(IPlayer))]
internal static class ToolSpeedPatch
{
    private static void Postfix(CollectibleObject __instance, IPlayer? __3, ref float __result)
    {
        if (__instance.Tool != null) __result *= WorldTuningSystem.ToolSpeedFor(__3?.Entity);
    }
}

[HarmonyPatch(typeof(Entity), nameof(Entity.ReceiveDamage))]
internal static class EnemyDamagePatch
{
    private static void Prefix(Entity __instance, DamageSource __0, ref float __1)
    {
        __1 = WorldTuningSystem.DamageFor(__instance, __0, __1);
    }
}
