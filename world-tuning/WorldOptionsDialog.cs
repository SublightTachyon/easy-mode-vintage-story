using System.Globalization;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

namespace WorldTuning;

internal sealed class WorldOptionsDialog(ICoreClientAPI api, IClientNetworkChannel channel)
    : GuiDialogGeneric("Customize World", api)
{
    private const string ComposerKey = "mainmenu-singleplayercustomize";
    private static readonly AccessTools.FieldRef<GuiScreenWorldCustomize, List<WorldConfigurationAttribute>> SortedAttributes =
        AccessTools.FieldRefAccess<GuiScreenWorldCustomize, List<WorldConfigurationAttribute>>("sortedAttributes");
    private static readonly Action<GuiScreenWorldCustomize> InitializeScreen =
        AccessTools.MethodDelegate<Action<GuiScreenWorldCustomize>>(AccessTools.Method(typeof(GuiScreenWorldCustomize), "InitGui"));
    private static readonly System.Reflection.MethodInfo CloneAttribute = AccessTools.Method(typeof(object), "MemberwiseClone");
    private GuiScreenWorldCustomize? screen;
    private WorldConfig? configuration;
    private (OptionState State, object Initial)[] initialValues = [];
    private bool closing;

    internal void Open(WorldOptionsSnapshot snapshot)
    {
        var runningGame = AccessTools.Field(typeof(ClientMain), "ScreenRunningGame").GetValue(capi.World);
        var manager = (ScreenManager?)AccessTools.Field(typeof(GuiScreen), "ScreenManager").GetValue(runningGame)
            ?? throw new InvalidOperationException("The running game's screen manager is unavailable.");
        var mods = capi.ModLoader.Mods.OfType<ModContainer>().ToList();
        configuration = new WorldConfig(mods) { IsNewWorld = false };
        if (configuration.PlayStyles.Count == 0)
            throw new InvalidOperationException("No world playstyles are available.");
        var playStyle = configuration.PlayStyles.FirstOrDefault(style => style.Code == snapshot.PlayStyle);
        configuration.selectPlayStyle((playStyle ?? configuration.PlayStyles[0]).Code);

        var options = snapshot.Options.ToDictionary(option => option.Key, StringComparer.OrdinalIgnoreCase);
        configuration.Seed = options.GetValueOrDefault("worldSeed")?.Value ?? "";
        if (int.TryParse(options.GetValueOrDefault("worldHeight")?.Value, out int height))
            configuration.MapsizeY = height;

        screen = new GuiScreenWorldCustomize(Finish, manager, null, configuration, []);
        var attributes = SortedAttributes(screen);
        initialValues = PrepareOptions(configuration, attributes, options, ModMetadata(mods));
        InitializeScreen(screen);
        SingleComposer = screen.ElementComposer;

        // This screen remains inside the running game's dialog manager. Its main-menu scale
        // listener would otherwise dispose the composer when the overlay is not CurrentScreen.
        screen.Dispose();
        var menuOffset = AccessTools.Method(typeof(GuiScreen), "Cmp_OnRecomposed").CreateDelegate<Action>(screen);
        SingleComposer.OnComposed -= menuOffset;
        SingleComposer.Bounds.absOffsetX = 0;
        SingleComposer.Bounds.WithAlignment(EnumDialogArea.CenterMiddle);
        var elements = AccessTools.FieldRefAccess<GuiComposer, Dictionary<string, GuiElement>>("interactiveElements")(SingleComposer);
        foreach (var paste in elements.Values.OfType<GuiElementToggleButton>())
            paste.Enabled = false;
        SingleComposer.ReCompose();
        TryOpen();
    }

    private static ModInfo ModMetadata(IEnumerable<ModContainer> mods) =>
        mods.First(mod => mod.Info.ModID == WorldTuningSystem.Id).Info;

    internal static (OptionState State, object Initial)[] PrepareOptions(WorldConfig config,
        List<WorldConfigurationAttribute> attributes, Dictionary<string, OptionState> options, ModInfo mod)
    {
        var result = new List<(OptionState, object)>();
        attributes.RemoveAll(attribute => !options.ContainsKey(attribute.Code));
        const string survival = "survivalchallenges";
        int insertAt = attributes.FindLastIndex(attribute => attribute.Category == survival) + 1;
        foreach (var option in options.Values.Where(option => option.Category == WorldOption.Multipliers))
        {
            attributes.Insert(insertAt++, new WorldConfigurationAttribute
            {
                Code = option.Key,
                Category = survival,
                DataType = EnumDataType.DoubleInput,
                Default = "1",
                OnCustomizeScreen = true,
                ModInfo = mod
            });
        }

        for (int i = 0; i < attributes.Count; i++)
        {
            var attribute = (WorldConfigurationAttribute)CloneAttribute.Invoke(attributes[i], null)!;
            attributes[i] = attribute;
            var option = options[attribute.Code];
            attribute.OnlyDuringWorldCreate = option.LockReason.Length > 0;
            if (attribute.DataType is EnumDataType.DropDown or EnumDataType.StringRange &&
                attribute.Values is { Length: > 0 } choices && !choices.Contains(option.Value))
            {
                var names = attribute.Names ?? choices;
                attribute.Names = [.. names, option.Value];
                attribute.Values = [.. choices, option.Value];
            }
            var value = attribute.stringToValue(option.Value) ?? attribute.TypedDefault;
            config.WorldConfigsCustom[attribute.Code] = new WorldConfigurationValue
            {
                Code = attribute.Code,
                Attribute = attribute,
                Value = value
            };
            result.Add((option, value));
        }
        return result.ToArray();
    }

    internal static WorldOptionChange[] CollectChanges(WorldConfig config,
        IEnumerable<(OptionState State, object Initial)> previous)
    {
        var changes = new List<WorldOptionChange>();
        foreach (var (option, initial) in previous)
        {
            if (option.LockReason.Length != 0 ||
                !config.WorldConfigsCustom.TryGetValue(option.Key, out var setting) ||
                Equals(initial, setting.Value)) continue;

            string value = setting.Value is bool boolean ? (boolean ? "true" : "false")
                : Convert.ToString(setting.Value, CultureInfo.InvariantCulture) ?? "";
            changes.Add(new WorldOptionChange { Key = option.Key, Value = value });
        }
        return changes.ToArray();
    }

    private void Finish(bool apply)
    {
        if (closing) return;
        closing = true;
        if (apply && configuration is not null && channel.Connected)
            channel.SendPacket(new WorldOptionsApply { Changes = CollectChanges(configuration, initialValues) });
        capi.Event.EnqueueMainThreadTask(() => TryClose(), "worldtuning-close");
    }

    public override void OnGuiClosed()
    {
        closing = true;
        capi.Event.EnqueueMainThreadTask(Dispose, "worldtuning-dispose");
    }

    public override void Dispose()
    {
        if (screen is null) return;
        screen.Dispose();
        var composers = ScreenManager.GuiComposers;
        if (composers.Composers.TryGetValue(ComposerKey, out var owned) &&
            ReferenceEquals(owned, screen.ElementComposer))
            composers.Dispose(ComposerKey);
        screen = null;
    }
}
