using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EasyModeDrops;

internal static class WildForage
{
    private const string PlacementKey = "easymodedrops:placed-forage";

    internal static bool IsEligible(Block? block)
    {
        if (block?.Code?.Domain != "game") return false;
        if (block is BlockMushroom or BlockSeashell) return true;
        return block is BlockPlant && block.FirstCodePart() == "flower";
    }

    internal static bool IsWild(Block block, IWorldAccessor world, BlockPos pos)
    {
        if (!IsEligible(block)) return false;
        var chunk = world.BlockAccessor.GetChunkAtBlockPos(pos);
        return chunk != null && !chunk.GetModdata(PlacementKey, Array.Empty<int>()).Contains(LocalIndex(pos));
    }

    // Version 1.6 also recorded placements of pineapple crops.
    internal static bool CanHavePlacementRecord(Block? block) =>
        IsEligible(block) || (block is BlockCrop && block.Code is { Domain: "game" } code &&
            code.Path.StartsWith("crop-pineapple-", StringComparison.Ordinal));

    internal static void SetPlaced(IWorldAccessor world, BlockPos pos, bool placed)
    {
        var chunk = world.BlockAccessor.GetChunkAtBlockPos(pos);
        if (chunk == null) return;

        int index = LocalIndex(pos);
        int[] entries = chunk.GetModdata(PlacementKey, Array.Empty<int>());
        if (entries.Contains(index) == placed) return;

        if (placed)
            chunk.SetModdata<int[]>(PlacementKey, [.. entries, index]);
        else if (entries.Length == 1)
            chunk.RemoveModdata(PlacementKey);
        else
            chunk.SetModdata(PlacementKey, entries.Where(entry => entry != index).ToArray());
        chunk.MarkModified();
    }

    internal static void ClearIfRemoved(IWorldAccessor world, BlockPos pos)
    {
        if (!IsEligible(world.BlockAccessor.GetBlock(pos))) SetPlaced(world, pos, false);
    }

    private static int LocalIndex(BlockPos pos)
    {
        const int size = GlobalConstants.ChunkSize;
        const int mask = size - 1;
        return ((pos.Y & mask) * size + (pos.Z & mask)) * size + (pos.X & mask);
    }
}

[HarmonyPatch(typeof(Block), nameof(Block.OnBlockBroken))]
internal static class ForageBreakCleanup
{
    private static void Postfix(Block __instance, IWorldAccessor __0, BlockPos __1)
    {
        if (__0.Side == EnumAppSide.Server && WildForage.CanHavePlacementRecord(__instance))
            WildForage.ClearIfRemoved(__0, __1);
    }
}

internal static class FruitHarvest
{
    internal static bool IsMaturePumpkin(Block? block) => block?.Code is { Domain: "game", Path: "pumpkin-fruit-4" };

    internal static bool IsFruitDrop(Block source, Block? drop) =>
        (IsMaturePumpkin(source) && IsMaturePumpkin(drop)) ||
        (source is BlockCrop && source.Code is { Domain: "game", Path: "crop-pineapple-16" } &&
         drop?.Code is { Domain: "game", Path: "pineapple" });
}

// Natural seashells and grown pumpkins use the source block's pick stack.
[HarmonyPatch(typeof(BlockBehaviorRightClickPickup), nameof(BlockBehaviorRightClickPickup.OnBlockInteractStart))]
internal static class HarvestPickup
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.Method(typeof(Block), nameof(Block.OnPickBlock));
        var replacement = AccessTools.Method(typeof(HarvestPickup), nameof(PickBlock));
        var give = AccessTools.Method(typeof(IPlayerInventoryManager), nameof(IPlayerInventoryManager.TryGiveItemstack),
            [typeof(ItemStack), typeof(bool)]);
        var giveHarvest = AccessTools.Method(typeof(HarvestPickup), nameof(TryGiveHarvest));
        var boosted = EasyModeDropsSystem.ReplaceCall(instructions, original, replacement);
        return EasyModeDropsSystem.ReplaceCall(boosted, give, giveHarvest);
    }

    private static ItemStack PickBlock(Block block, IWorldAccessor world, BlockPos pos)
    {
        var stack = block.OnPickBlock(world, pos);
        if (world.Side == EnumAppSide.Server && stack is { Class: EnumItemClass.Block, StackSize: > 0 } &&
            (FruitHarvest.IsFruitDrop(block, stack.Block) ||
             (block is BlockSeashell && stack.Block is BlockSeashell && WildForage.IsWild(block, world, pos))))
        {
            stack = stack.Clone();
            stack.StackSize = EasyModeDropsSystem.Triple(stack.StackSize);
        }
        return stack;
    }

    private static bool TryGiveHarvest(IPlayerInventoryManager inventory, ItemStack stack, bool notify)
    {
        bool harvest = stack.Class == EnumItemClass.Block && (FruitHarvest.IsMaturePumpkin(stack.Block) || stack.Block is BlockSeashell);
        bool accepted = inventory.TryGiveItemstack(stack, notify);
        return harvest ? stack.StackSize == 0 : accepted;
    }
}
