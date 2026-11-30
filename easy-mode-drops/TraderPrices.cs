using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace EasyModeDrops;

[HarmonyPatch]
internal static class TraderPrices
{
    internal static bool IsServer(InventoryTrader inventory) => inventory.Api?.Side == EnumAppSide.Server;

    internal static int BuyPrice(int price) => price > 0 ? price / 2 + price % 2 : price;

    internal static int SellPrice(int price) => price > 0 ? (int)Math.Min(2L * price, int.MaxValue) : price;

    private static int GetBuyPrice(ResolvedTradeItem offer, InventoryTrader inventory) =>
        IsServer(inventory) ? BuyPrice(offer.Price) : offer.Price;

    private static int GetSellPrice(ResolvedTradeItem offer, InventoryTrader inventory) =>
        IsServer(inventory) ? SellPrice(offer.Price) : offer.Price;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(typeof(InventoryTrader), nameof(InventoryTrader.GetTotalCost));
        yield return AccessTools.Method(typeof(InventoryTrader), nameof(InventoryTrader.GetTotalGain));
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var price = AccessTools.Field(typeof(ResolvedTradeItem), nameof(ResolvedTradeItem.Price));
        var adjustedPrice = AccessTools.Method(typeof(TraderPrices), __originalMethod.Name == nameof(InventoryTrader.GetTotalCost)
            ? nameof(GetBuyPrice)
            : nameof(GetSellPrice));
        bool replaced = false;
        foreach (var instruction in instructions)
        {
            if (instruction.LoadsField(price))
            {
                var loadInventory = new CodeInstruction(OpCodes.Ldarg_0)
                    .MoveLabelsFrom(instruction)
                    .MoveBlocksFrom(instruction);
                yield return loadInventory;
                yield return new CodeInstruction(OpCodes.Call, adjustedPrice);
                replaced = true;
            }
            else
            {
                yield return instruction;
            }
        }

        if (!replaced)
            throw new InvalidOperationException($"Trader cart pricing field was missing from {__originalMethod.Name}.");
    }
}

[HarmonyPatch(typeof(InventoryTrader), nameof(InventoryTrader.ToTreeAttributes))]
internal static class TraderPriceSync
{
    private static void Postfix(InventoryTrader __instance, ITreeAttribute __0)
    {
        if (!TraderSaveScope.Active && TraderPrices.IsServer(__instance))
            ApplyPrices(__instance, __0);
    }

    internal static void ApplyPrices(InventoryTrader inventory, ITreeAttribute attributes)
    {
        if (attributes.GetTreeAttribute("tradeItems") is not { } offers) return;

        // The client reads these prices for its tooltips and cart totals.
        foreach (var entry in offers)
        {
            if (!int.TryParse(entry.Key, out int index) || index < 0 || index >= inventory.Count ||
                entry.Value is not ITreeAttribute offerAttributes ||
                inventory[index] is not ItemSlotTrade { TradeItem: { } offer } slot)
                continue;

            // IsBuyingSlot is from the trader's perspective.
            offerAttributes.SetInt("price", slot.IsBuyingSlot
                ? TraderPrices.SellPrice(offer.Price)
                : TraderPrices.BuyPrice(offer.Price));
        }
    }
}

[HarmonyPatch(typeof(EntityTradingHumanoid), nameof(EntityTradingHumanoid.ToBytes))]
internal static class TraderSaveScope
{
    [ThreadStatic]
    private static int depth;

    internal static bool Active => depth > 0;

    private static void Prefix(EntityTradingHumanoid __instance, bool __1, out bool __state)
    {
        // The game passes forClient=false when saving the entity to disk.
        __state = !__1 && __instance.Inventory is { } inventory && TraderPrices.IsServer(inventory);
        if (__state) depth++;
    }

    private static void Finalizer(EntityTradingHumanoid __instance, bool __state)
    {
        if (!__state) return;
        depth--;

        // Pending watched-attribute updates can still read this tree after the save.
        if (__instance.WatchedAttributes.GetTreeAttribute("traderInventory") is { } store)
            TraderPriceSync.ApplyPrices(__instance.Inventory, store);
    }
}
