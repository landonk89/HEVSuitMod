using Comfort.Common;
using EFT;
using EFT.UI;
using SPTushonka.Reflection.Commands;
using System;
using System.Threading.Tasks;

namespace HEVSuitMod.Tools;

// SPT 5.0's own [ConsoleCommand] (EFT.Console.Core) is an IL2CPP attribute, so a managed
// method can't carry it and ConsoleProcessor.RegisterCommand<T>() can't see it. SPTushonka
// ships a managed equivalent that ConsoleCommandRegistry scans for static methods; it
// invokes them synchronously, so the async part of `impulse` is detached here.
public static class ImpulseCommands
{
	[ConsoleCommand("impulse", description: "Try 101 :)", aliases: ["i"])]
	public static void Impulse(string command)
	{
		_ = HandleAsync(command);
	}

	private static async Task HandleAsync(string command)
	{
		try
		{
			if (!Singleton<GameWorld>.Instantiated)
			{
				ConsoleScreen.LogError("Impulse commands only work in-raid.");
				return;
			}

			if (!int.TryParse(command, out var impulseValue))
			{
				ConsoleScreen.LogError($"Couldn't parse int value {command}");
				return;
			}

			switch (impulseValue)
			{
				// Play a random sentence
				case 1:
					HEVSuitMod.Instance.VoiceController?.PlaySentenceById(HEVSuitMod.Instance.SentenceParser?.allSentences.PickRandom().Identifier);
					break;

				// Full health restore, ammo for the held weapon, and every equipped weapon's magazines (plus compatible spares) filled
				case 101:
					ConsoleScreen.Log("Cheater!");
					CheatCommands.RestoreHealth();
					await CheatCommands.GiveAmmo();
					await CheatCommands.FillInventoryMagazines();
					break;

				// Dump inventory + weapon state to the BepInEx log (ghost-mag diagnostics)
				case 102:
					CheatCommands.DumpInventoryState();
					break;

				// Give the HEV suit (server-registered custom item) and equip it in the vest slot
				case 103:
					ConsoleScreen.Log("Cheater!");
					CheatCommands.GiveHevSuit();
					break;
			}
		}
		catch (Exception ex)
		{
			// The registry fires this detached; surface failures in the console instead of
			// letting them die silently on the thread pool.
			ConsoleScreen.LogError($"impulse {command}: {ex.Message}");
		}
	}
}