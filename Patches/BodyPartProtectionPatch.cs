using EFT;
using EFT.HealthSystem;
using HarmonyLib;
using SPT.Reflection.Patching;
using System.Reflection;

namespace HEVSuitMod.Patches;

/// <summary>
/// The suit's plating keeps the wearer's limbs and stomach in service: they still take
/// damage, but never reach the blacked-out (destroyed) state. Head and chest are left
/// alone — losing those is fatal rather than disabling, and that is the suit's
/// keep-you-alive job (see PlayerKillPatch), not a blackout to prevent.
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

		// Limbs and the stomach can be damaged but never blacked out; everything else
		// (head, chest, common) keeps the game's normal behavior.
		return bodyPart is not (EBodyPart.Stomach or EBodyPart.LeftArm or EBodyPart.RightArm
			or EBodyPart.LeftLeg or EBodyPart.RightLeg);
	}
}