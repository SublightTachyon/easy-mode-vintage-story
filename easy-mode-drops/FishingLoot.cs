using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.GameContent;

namespace EasyModeDrops;

[HarmonyPatch(typeof(EntityBobber), nameof(EntityBobber.TryCatchFish))]
internal static class FishingLoot
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var newStack = AccessTools.Constructor(typeof(ItemStack), [typeof(CollectibleObject), typeof(int)]);
        var give = AccessTools.Method(typeof(Entity), nameof(Entity.TryGiveItemStack), [typeof(ItemStack)]);
        var giveDirect = AccessTools.Method(typeof(FishingLoot), nameof(GiveDirectCatch));
        var giveExisting = AccessTools.Method(typeof(FishingLoot), nameof(TryGiveExistingCatch));
        bool sawDirectReward = false;
        bool patchedDirect = false;
        bool patchedExisting = false;
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, newStack))
                sawDirectReward = true;

            if (instruction.Calls(give) && !patchedDirect)
            {
                // An existing fish goes through Entity.GetDrops. Only the direct catch needs tripling.
                instruction.opcode = OpCodes.Call;
                instruction.operand = sawDirectReward ? giveDirect : giveExisting;
                if (sawDirectReward) patchedDirect = true;
                else patchedExisting = true;
            }

            yield return instruction;
        }

        if (!patchedDirect || !patchedExisting)
            throw new InvalidOperationException("Drop hook could not find both fishing rewards.");
    }

    private static bool GiveDirectCatch(Entity catcher, ItemStack stack)
    {
        if (catcher.World?.Side != EnumAppSide.Server ||
            stack.Collectible.Code?.Path.StartsWith("fishraw-", StringComparison.Ordinal) != true)
            return catcher.TryGiveItemStack(stack);

        foreach (var portion in EasyModeDropsSystem.SplitStack(stack, EasyModeDropsSystem.Triple(stack.StackSize)))
        {
            if (!TryGiveExistingCatch(catcher, portion) && portion.StackSize > 0)
                catcher.World.SpawnItemEntity(portion, catcher.Pos.XYZ);
        }
        return true;
    }

    private static bool TryGiveExistingCatch(Entity catcher, ItemStack stack)
    {
        bool accepted = catcher.TryGiveItemStack(stack);
        // A player's inventory can accept part of the stack and report success.
        return catcher is EntityPlayer ? stack.StackSize == 0 : accepted;
    }
}
