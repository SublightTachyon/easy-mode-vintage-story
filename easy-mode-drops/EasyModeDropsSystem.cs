using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace EasyModeDrops;

public sealed class EasyModeDropsSystem : ModSystem
{
    private Harmony? harmony;
    private ICoreServerAPI? serverApi;

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public override void Start(ICoreAPI api)
    {
        harmony = new Harmony(Mod.Info.ModID);
        try
        {
            harmony.PatchAll(typeof(EasyModeDropsSystem).Assembly);
        }
        catch
        {
            Dispose();
            throw;
        }

        api.Logger.Notification("[Easy Mode Drops] Block item drops, wild forage, mature pumpkins, pineapples, fishing, stackable panning finds, peat deposits, tree felling, and mob loot: 3x. Ordinary block limit: 1. Mob loot has a 50% roll floor. Animals take 2x damage from players. Trader purchases cost half and sales pay double.");
    }

    public override void AssetsFinalize(ICoreAPI api)
    {
        api.EntityTagRegistry.TryCreateTagSet(out AnimalDamage.AnimalTag, (ReadOnlySpan<string>)["animal"]);
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        serverApi = api;
        api.Event.DidPlaceBlock += OnPlayerPlacedBlock;
        api.Event.DidBreakBlock += OnPlayerBrokeBlock;
    }

    private void OnPlayerPlacedBlock(IServerPlayer player, int oldBlockId, BlockSelection selection, ItemStack stack)
    {
        if (serverApi is not { } api) return;
        var pos = selection.Position;
        if (WildForage.IsEligible(api.World.BlockAccessor.GetBlock(pos)))
            WildForage.SetPlaced(api.World, pos, true);
        else if (WildForage.CanHavePlacementRecord(api.World.GetBlock(oldBlockId)))
            WildForage.SetPlaced(api.World, pos, false);
    }

    private void OnPlayerBrokeBlock(IServerPlayer player, int oldBlockId, BlockSelection selection)
    {
        if (serverApi is { } api && WildForage.CanHavePlacementRecord(api.World.GetBlock(oldBlockId)))
            WildForage.ClearIfRemoved(api.World, selection.Position);
    }

    public override void Dispose()
    {
        if (serverApi is { } api)
        {
            api.Event.DidPlaceBlock -= OnPlayerPlacedBlock;
            api.Event.DidBreakBlock -= OnPlayerBrokeBlock;
            serverApi = null;
        }
        harmony?.UnpatchAll(harmony.Id);
        harmony = null;
        AnimalDamage.AnimalTag = TagSetFast.Empty;
    }

    internal static IEnumerable<MethodInfo> DropOverrides(MethodInfo root)
    {
        yield return root;
        var parameters = root.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
        foreach (Type type in LoadedTypes())
        {
            if (!type.IsSubclassOf(root.DeclaringType!) || type.ContainsGenericParameters) continue;

            var method = type.GetMethod(root.Name, BindingFlags.DeclaredOnly | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.Instance, null, parameters, null);
            if (method != null && !method.IsAbstract && method.GetBaseDefinition() == root)
                yield return method;
        }
    }

    internal static IEnumerable<Type> LoadedTypes()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) continue;

            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException)
            {
                // The game rejects these assemblies. Even a type that loaded can
                // reference a broken type in its method body.
                continue;
            }

            foreach (Type type in types) yield return type;
        }
    }

    internal static int Triple(int quantity) => (int)Math.Min((long)quantity * 3, int.MaxValue);

    internal static IEnumerable<CodeInstruction> ReplaceCall(
        IEnumerable<CodeInstruction> instructions, MethodInfo original, MethodInfo replacement)
    {
        bool replaced = false;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(original))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                replaced = true;
            }
            yield return instruction;
        }

        if (!replaced) throw new InvalidOperationException($"Drop hook could not find {original}.");
    }

    internal static ItemStack[]? TripleStacks(ItemStack[]? drops)
    {
        if (drops == null || drops.Length == 0) return drops;

        var result = new List<ItemStack>(drops.Length);
        foreach (var stack in drops)
        {
            if (stack is { StackSize: > 0 }) result.AddRange(SplitStack(stack, Triple(stack.StackSize)));
        }

        return result.ToArray();
    }

    internal static IEnumerable<ItemStack> SplitStack(ItemStack stack, int quantity)
    {
        int maxStackSize = Math.Max(1, stack.Collectible.MaxStackSize);
        while (quantity > 0)
        {
            var copy = stack.Clone();
            copy.StackSize = Math.Min(maxStackSize, quantity);
            quantity -= copy.StackSize;
            yield return copy;
        }
    }
}

[HarmonyPatch(typeof(Entity), nameof(Entity.ReceiveDamage))]
internal static class AnimalDamage
{
    internal static TagSetFast AnimalTag;

    private static void Prefix(Entity __instance, DamageSource __0, ref float __1)
    {
        if (__1 <= 0 || __0.Type == EnumDamageType.Heal ||
            __instance.World?.Side != EnumAppSide.Server || __instance is EntityPlayer)
            return;

        // Vanilla fish have a dedicated class and no animal tag.
        if (__instance is not EntityFish && !__instance.Tags.Overlaps(AnimalTag))
            return;

        var attacker = __0.GetCauseEntity();
        if (attacker is IProjectile projectile) attacker = projectile.FiredBy;
        if (attacker is EntityPlayer) __1 *= 2;
    }
}

// Scope the exception to the actual BreakBlock calls made by the axe's tree loop.
[HarmonyPatch(typeof(ItemAxe), nameof(ItemAxe.OnBlockBrokenWith))]
internal static class TreeFelling
{
    [ThreadStatic]
    private static BlockPos? fellingPosition;

    internal static bool Includes(BlockPos pos) => fellingPosition?.Equals(pos) == true;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.Method(typeof(IBlockAccessor), nameof(IBlockAccessor.BreakBlock),
            [typeof(BlockPos), typeof(IPlayer), typeof(float)]);
        var replacement = AccessTools.Method(typeof(TreeFelling), nameof(BreakTreeBlock));
        return EasyModeDropsSystem.ReplaceCall(instructions, original, replacement);
    }

    private static void BreakTreeBlock(IBlockAccessor accessor, BlockPos pos, IPlayer player, float multiplier)
    {
        var previous = fellingPosition;
        fellingPosition = pos.Copy();
        try { accessor.BreakBlock(pos, player, multiplier); }
        finally { fellingPosition = previous; }
    }
}

// Reeds roll their drops directly when harvested, bypassing Block.GetDrops.
[HarmonyPatch(typeof(BlockReeds), nameof(BlockReeds.OnBlockBroken))]
internal static class ReedHarvestDrops
{
    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.Method(typeof(BlockDropItemStack), nameof(BlockDropItemStack.GetNextItemStack),
            [typeof(float)]);
        var replacement = AccessTools.Method(typeof(ReedHarvestDrops), nameof(RollReedDrop));
        return EasyModeDropsSystem.ReplaceCall(instructions, original, replacement);
    }

    private static ItemStack? RollReedDrop(BlockDropItemStack entry, float multiplier)
    {
        var stack = entry.GetNextItemStack(multiplier);
        if (stack is { StackSize: > 0 })
            stack.StackSize = EasyModeDropsSystem.Triple(stack.StackSize);
        return stack;
    }
}

[HarmonyPatch]
internal static class BlockDrops
{
    [ThreadStatic]
    private static int depth;

    internal static bool InProgress => depth > 0;

    private static IEnumerable<MethodBase> TargetMethods() => EasyModeDropsSystem.DropOverrides(
        AccessTools.DeclaredMethod(typeof(Block), nameof(Block.GetDrops),
            [typeof(IWorldAccessor), typeof(BlockPos), typeof(IPlayer), typeof(float)]));

    private static void Prefix(IWorldAccessor __0, out bool __state)
    {
        __state = __0.Side == EnumAppSide.Server;
        if (__state) depth++;
    }

    private static void Postfix(Block __instance, IWorldAccessor __0, BlockPos __1, bool __state, ref ItemStack[]? __result)
    {
        if (!__state || depth != 1 || __result == null) return;
        string? sourcePath = __instance.Code?.Path;
        bool tripleWholeDrop = TreeFelling.Includes(__1) || __instance is BlockReeds ||
            __instance.BlockMaterial == EnumBlockMaterial.Ore ||
            sourcePath?.StartsWith("tallgrass-", StringComparison.Ordinal) == true;
        // Peat bricks are technically blocks, but digging a peat deposit yields them as fuel.
        bool peatDeposit = __instance is BlockSoilDeposit &&
            sourcePath?.StartsWith("peat-", StringComparison.Ordinal) == true;
        bool wildForage = WildForage.IsWild(__instance, __0, __1);
        var result = new List<ItemStack>(__result.Length);
        bool addedOrdinaryBlock = false;
        bool boosted = false;
        foreach (var stack in __result)
        {
            if (stack == null || stack.StackSize <= 0)
            {
                result.Add(stack!);
                continue;
            }

            if (stack.Class == EnumItemClass.Item || tripleWholeDrop || (peatDeposit && stack.Block is BlockPeatbrick) ||
                FruitHarvest.IsFruitDrop(__instance, stack.Block) || (wildForage && WildForage.IsEligible(stack.Block)))
            {
                result.AddRange(EasyModeDropsSystem.SplitStack(stack, EasyModeDropsSystem.Triple(stack.StackSize)));
                boosted = true;
                continue;
            }

            if (addedOrdinaryBlock) continue;
            var copy = stack.Clone();
            copy.StackSize = 1;
            result.Add(copy);
            addedOrdinaryBlock = true;
        }

        if (addedOrdinaryBlock || boosted) __result = result.ToArray();
    }

    private static void Finalizer(bool __state)
    {
        if (__state) depth--;
    }
}

// These harvesters roll item drops outside Block.GetDrops.
[HarmonyPatch]
internal static class DirectBlockHarvest
{
    [ThreadStatic]
    private static int depth;

    internal static bool Active => depth > 0;

    private static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.DeclaredMethod(typeof(BlockBehaviorHarvestable), nameof(BlockBehaviorHarvestable.OnBlockInteractStop));
        yield return AccessTools.DeclaredMethod(typeof(BEBehaviorFruitingBush), nameof(BEBehaviorFruitingBush.OnBlockInteractStop));
        yield return AccessTools.DeclaredMethod(typeof(BlockEntityFruitTreePart), nameof(BlockEntityFruitTreePart.OnBlockInteractStop));
        yield return AccessTools.DeclaredMethod(typeof(BlockEntityFruitTreePart), nameof(BlockEntityFruitTreePart.OnBlockBroken));
        yield return AccessTools.DeclaredMethod(typeof(BlockTermiteMound), nameof(BlockTermiteMound.OnBlockBroken));
    }

    private static void Prefix(object __instance, object[] __args, out bool __state)
    {
        var world = __instance switch
        {
            BlockEntity entity => entity.Api?.World,
            Block => (IWorldAccessor)__args[0],
            _ => (IWorldAccessor)__args[1]
        };
        __state = world?.Side == EnumAppSide.Server;
        if (__state) depth++;
    }

    private static void Finalizer(bool __state)
    {
        if (__state) depth--;
    }
}

internal enum MobLootRoll
{
    None,
    Death,
    Harvest
}

[HarmonyPatch(typeof(BlockDropItemStack), nameof(BlockDropItemStack.GetNextItemStack))]
internal static class MobLoot
{
    [ThreadStatic]
    internal static MobLootRoll Current;

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var original = AccessTools.Method(typeof(GameMath), nameof(GameMath.RoundRandom), [typeof(Random), typeof(float)]);
        var replacement = AccessTools.Method(typeof(MobLoot), nameof(Roll));
        bool replaced = false;
        foreach (var instruction in instructions)
        {
            if (instruction.Calls(original))
            {
                // Pass the drop entry and game multiplier along with the sampled quantity.
                var loadEntry = new CodeInstruction(OpCodes.Ldarg_0);
                loadEntry.labels.AddRange(instruction.labels);
                loadEntry.blocks.AddRange(instruction.blocks);
                instruction.labels.Clear();
                instruction.blocks.Clear();
                yield return loadEntry;
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                instruction.operand = replacement;
                replaced = true;
            }
            yield return instruction;
        }

        if (!replaced) throw new InvalidOperationException("Drop hook could not find the quantity roll.");
    }

    private static int Roll(Random random, float quantity, BlockDropItemStack entry, float multiplier)
    {
        if (Current != MobLootRoll.None && multiplier > 0 &&
            (entry.Quantity.avg > 0 || entry.Quantity.var > 0 || quantity > 0))
            quantity = Math.Max(0.5f, quantity);

        int rolled = GameMath.RoundRandom(random, quantity);
        // Carcass inventories split stacks later in the harvest method.
        return Current == MobLootRoll.Harvest && rolled > 0 ? EasyModeDropsSystem.Triple(rolled) : rolled;
    }
}

[HarmonyPatch(typeof(BlockDropItemStack), nameof(BlockDropItemStack.GetNextItemStack))]
internal static class DirectBlockHarvestRolls
{
    private static void Postfix(ItemStack? __result)
    {
        if (DirectBlockHarvest.Active && !BlockDrops.InProgress && MobLoot.Current == MobLootRoll.None &&
            __result is { Class: EnumItemClass.Item, StackSize: > 0 })
            __result.StackSize = EasyModeDropsSystem.Triple(__result.StackSize);
    }
}

[HarmonyPatch]
internal static class DeathDrops
{
    private static IEnumerable<MethodBase> TargetMethods() => EasyModeDropsSystem.DropOverrides(
        AccessTools.DeclaredMethod(typeof(Entity), nameof(Entity.GetDrops),
            [typeof(IWorldAccessor), typeof(BlockPos), typeof(IPlayer)]));

    private static void Prefix(Entity __instance, IWorldAccessor __0, out MobLootRoll __state)
    {
        __state = MobLoot.Current;
        MobLoot.Current = __0.Side == EnumAppSide.Server && __instance is EntityAgent and not EntityPlayer
            ? MobLootRoll.Death : MobLootRoll.None;
    }

    private static void Postfix(MobLootRoll __state, ref ItemStack[]? __result)
    {
        if (MobLoot.Current == MobLootRoll.Death && __state != MobLootRoll.Death)
            __result = EasyModeDropsSystem.TripleStacks(__result);
    }

    private static void Finalizer(MobLootRoll __state) => MobLoot.Current = __state;
}

[HarmonyPatch(typeof(EntityBehaviorHarvestable), nameof(EntityBehaviorHarvestable.GenerateDrops))]
internal static class HarvestDrops
{
    private static void Prefix(out MobLootRoll __state)
    {
        __state = MobLoot.Current;
        MobLoot.Current = MobLootRoll.Harvest;
    }

    private static void Finalizer(MobLootRoll __state) => MobLoot.Current = __state;
}

[HarmonyPatch]
internal static class SupplementalHarvestDrops
{
    private static IEnumerable<MethodBase> TargetMethods()
    {
        var contract = typeof(IHarvestableDrops);
        var methods = new HashSet<MethodInfo>();
        foreach (var type in EasyModeDropsSystem.LoadedTypes())
        {
            if (!type.IsClass || type.IsAbstract || type.ContainsGenericParameters || !contract.IsAssignableFrom(type))
                continue;

            var map = type.GetInterfaceMap(contract);
            foreach (var method in map.TargetMethods)
                if (method.DeclaringType != contract) methods.Add(method);
        }
        return methods;
    }

    private static void Prefix(out MobLootRoll __state)
    {
        __state = MobLoot.Current;
        if (__state == MobLootRoll.Harvest) MobLoot.Current = MobLootRoll.Death;
    }

    private static void Postfix(MobLootRoll __state, ref ItemStack[]? __result)
    {
        if (__state == MobLootRoll.Harvest) __result = EasyModeDropsSystem.TripleStacks(__result);
    }

    private static void Finalizer(MobLootRoll __state) => MobLoot.Current = __state;
}
