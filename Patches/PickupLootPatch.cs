using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Reflection;

namespace HEVSuitMod.Patches;

/// <summary>
/// Fire an event when loot is picked up by the player
/// </summary>
internal class PickupLootPatch : ModulePatch
{
	public static event Action<Item> PickupLootEvent;

	protected override MethodBase GetTargetMethod()
	{
		// 4.1's InteractionContextHelper.smethod_10 was renamed PickupAction in 5.0 (and gained
		// a trailing completeAction parameter).
		return AccessTools.Method(typeof(InteractionContextHelper), nameof(InteractionContextHelper.PickupAction));
	}

	[PatchPostfix]
	private static void Postfix(Player owner, Item rootItem)
	{
		// PickupAction runs for any owner, bots included; the HUD should only react to
		// the local player's pickups.
		if (owner != GamePlayerOwner.MyPlayer)
			return;

		if (rootItem != null)
			PickupLootEvent?.Invoke(rootItem);
	}
}
