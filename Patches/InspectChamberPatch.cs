using EFT;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Reflection;

namespace HEVSuitMod.Patches;

/// <summary>
/// Intercepts weapon chamber inspection and plays a voiceline of the ammotype
/// </summary>
internal class InspectChamberPatch : ModulePatch
{
	public static event Action ChamberInspectEvent;

	protected override MethodBase GetTargetMethod()
	{
		// IL2CPP inlines Player.FirearmController.CheckChamber into ClientFirearmController's
		// override, so the base never runs for the local player (SPT0002). Patch the override
		// the client actually calls; the HandsController guard below still limits it to the
		// local player, exactly as patching the base did.
		return AccessTools.Method(typeof(ClientFirearmController), nameof(ClientFirearmController.CheckChamber));
	}

	[PatchPostfix]
	private static void PostFix(ClientFirearmController __instance)
	{
		if (GamePlayerOwner.MyPlayer?.HandsController == __instance)
			ChamberInspectEvent?.Invoke();
	}
}
