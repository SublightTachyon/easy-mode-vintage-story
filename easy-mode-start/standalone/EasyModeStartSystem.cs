using System;
using System.Text.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EasyModeStart;

public sealed class EasyModeStartSystem : ModSystem
{
    private const string PendingKit = "easymodestart:pendingKit";
    private ICoreServerAPI? server;
    private ItemStack[] starterItems = [];

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        // The installed add-on takes precedence if both editions are enabled.
        if (api.ModLoader.IsModEnabled("easymodestartkits")) return;

        using var kitStream = typeof(EasyModeStartSystem).Assembly.GetManifestResourceStream("EasyModeStart.Kit.json")
            ?? throw new InvalidOperationException("Easy Mode Start kit resource is missing.");
        using var kit = JsonDocument.Parse(kitStream);
        var entries = kit.RootElement.GetProperty("items");
        var items = new ItemStack[entries.GetArrayLength()];
        var index = 0;
        foreach (var entry in entries.EnumerateArray())
        {
            var code = new AssetLocation(entry.GetProperty("code").GetString());
            var item = api.World.GetItem(code);
            if (item == null || item.Id == 0)
            {
                api.Logger.Error("[Easy Mode Start] Could not resolve starter item {0}.", code);
                return;
            }

            items[index++] = new ItemStack(item, entry.GetProperty("quantity").GetInt32());
        }

        starterItems = items;
        server = api;
        api.Event.PlayerCreate += QueueKit;
        api.Event.PlayerReady += GiveKit;
    }

    private static void QueueKit(IServerPlayer player)
    {
        player.Entity.Attributes.SetBool(PendingKit, true);
    }

    private void GiveKit(IServerPlayer player)
    {
        var entity = player.Entity;
        if (!entity.Attributes.GetBool(PendingKit)) return;

        entity.Attributes.RemoveAttribute(PendingKit);
        foreach (var starterItem in starterItems)
        {
            var stack = starterItem.Clone();
            player.InventoryManager.TryGiveItemstack(stack, slotNotifyEffect: true);
            if (stack.StackSize > 0)
            {
                server!.World.SpawnItemEntity(stack, entity.Pos.XYZ);
            }
        }
    }

    public override void Dispose()
    {
        if (server == null) return;
        server.Event.PlayerCreate -= QueueKit;
        server.Event.PlayerReady -= GiveKit;
    }
}
