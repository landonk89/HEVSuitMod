using EFT;
using EFT.HealthSystem;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System.Reflection;

namespace HEVSuitMod.Patches;

/// <summary>
/// The suit's plating keeps the wearer's limbs, stomach, and chest in service: they still
/// take damage, but never reach the blacked-out (destroyed) state. The head is left alone —
/// losing it is fatal rather than disabling. Whether a chest hit kills is decided by the
/// Common health aggregate (see PlayerKillPatch), not by the part's own destroyed state.
/// </summary>
internal class BodyPartProtectionPatch : ModulePatch
{
	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(ActiveHealthController), nameof(ActiveHealthController.DestroyBodyPart));
	}

	[PatchPrefix]
	private static bool Prefix(ref ActiveHealthController __instance, EBodyPart bodyPart)
	{
		if (__instance.Player != GamePlayerOwner.MyPlayer)
			return true; // Other entities' health works normally

		// Limbs, the stomach, and the chest can be damaged but never blacked out; the head
		// and common keep the game's normal behavior.
		return bodyPart is not (EBodyPart.Stomach or EBodyPart.Chest or EBodyPart.LeftArm
			or EBodyPart.RightArm or EBodyPart.LeftLeg or EBodyPart.RightLeg);
	}
}