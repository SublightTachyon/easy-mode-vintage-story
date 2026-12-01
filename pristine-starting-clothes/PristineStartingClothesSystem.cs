using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace PristineStartingClothes;

public sealed class PristineStartingClothesSystem : ModSystem
{
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        api.Event.ServerRunPhase(EnumServerRunPhase.GameReady, () => SetStartingCondition(api));
    }

    private static void SetStartingCondition(ICoreServerAPI api)
    {
        var classes = api.ModLoader.GetModSystem<CharacterSystem>().characterClasses;
        int outfitCount = 0;
        int garmentCount = 0;

        foreach (var characterClass in classes)
        {
            int previousCount = garmentCount;
            foreach (var gear in characterClass.Gear)
            {
                var stack = gear.ResolvedItemStack;
                var wearable = stack?.Collectible.GetCollectibleInterface<IWearableStatsSupplier>();
                if (stack == null || wearable == null || wearable.IsArmorType(new DummySlot(stack)))
                {
                    continue;
                }

                // Character selection resolves the gear again, using these template attributes.
                var attributes = gear.Attributes?.Token?.DeepClone() as JObject ?? new JObject();
                attributes["condition"] = new JValue((object)1f);
                gear.Attributes = new JsonObject(attributes);
                stack.Attributes.SetFloat("condition", 1f);
                garmentCount++;
            }

            if (garmentCount > previousCount) outfitCount++;
        }

        api.Logger.Notification("[Pristine Starting Clothes] Set {0} garments across {1} class outfits to 100% condition.", garmentCount, outfitCount);
    }
}
