using EFT;
using EFT.InputSystem;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.Reflection;

namespace HEVSuitMod.Patches;

/// <summary>
/// A patch that raises an event when the raid timer panel is pulled up — the "watch time"
/// key (default O) and its timer-and-exits variant.
/// </summary>
internal class RaidTimerPatch : ModulePatch
{
	public static event Action RaidTimerEvent;

	protected override MethodBase GetTargetMethod()
	{
		return AccessTools.Method(typeof(GamePlayerOwner), nameof(GamePlayerOwner.TranslateCommand));
	}

	[PatchPostfix]
	private static void Postfix(GamePlayerOwner __instance, ECommand command)
	{
		// CanTranslateCommand is the game's own gate for whether the panel actually shows
		// (input not ignored, player alive), so only speak when it did.
		if (__instance.CanTranslateCommand(command)
			&& (command == ECommand.DisplayTimer || command == ECommand.DisplayTimerAndExits))
			RaidTimerEvent?.Invoke();
	}
}