using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace EasyModeDrops;

// CreateDrop runs after the pan finishes on the server. Boost only the successful roll.
[HarmonyPatch(typeof(BlockPan), "CreateDrop")]
internal static class PanningLoot
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var clone = AccessTools.Method(typeof(ItemStack), nameof(ItemStack.Clone), Type.EmptyTypes);
        var boost = AccessTools.Method(typeof(PanningLoot), nameof(CloneReward));
        var give = AccessTools.Method(typeof(IPlayerInventoryManager), nameof(IPlayerInventoryManager.TryGiveItemstack),
            [typeof(ItemStack), typeof(bool)]);
        var giveReward = AccessTools.Method(typeof(PanningLoot), nameof(TryGiveReward));
        var spawn = AccessTools.Method(typeof(IWorldAccessor), nameof(IWorldAccessor.SpawnItemEntity),
            [typeof(ItemStack), typeof(Vec3d), typeof(Vec3d)]);
        var spawnRemainder = AccessTools.Method(typeof(PanningLoot), nameof(SpawnRemainder));
        var boosted = EasyModeDropsSystem.ReplaceCall(instructions, clone, boost);
        var delivered = EasyModeDropsSystem.ReplaceCall(boosted, give, giveReward);
        return EasyModeDropsSystem.ReplaceCall(delivered, spawn, spawnRemainder);
    }

    private static ItemStack CloneReward(ItemStack template)
    {
        var reward = template.Clone();
        if (reward.StackSize > 0 && reward.Collectible.MaxStackSize > 1)
            reward.StackSize = EasyModeDropsSystem.Triple(reward.StackSize);
        return reward;
    }

    private static bool TryGiveReward(IPlayerInventoryManager inventory, ItemStack stack, bool notify)
    {
        bool accepted = inventory.TryGiveItemstack(stack, notify);
        // The inventory reports success even for a partial transfer.
        return stack.Collectible.MaxStackSize > 1 ? stack.StackSize == 0 : accepted;
    }

    private static Entity? SpawnRemainder(IWorldAccessor world, ItemStack stack, Vec3d pos, Vec3d? velocity)
    {
        int maxStackSize = stack.Collectible.MaxStackSize;
        if (maxStackSize <= 1 || stack.StackSize <= maxStackSize)
            return world.SpawnItemEntity(stack, pos, velocity);

        Entity? spawned = null;
        foreach (var portion in EasyModeDropsSystem.SplitStack(stack, stack.StackSize))
            spawned = world.SpawnItemEntity(portion, pos, velocity);
        return spawned;
    }
}
