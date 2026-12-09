using Comfort.Common;
using EFT;
using EFT.Console.Core;
using EFT.UI;
using System.Threading.Tasks;

namespace HEVSuitMod.Tools;

[ConsoleCommand("impulse", "", null, "Try 101 :)", ["i"])]
public class ImpulseCommand(string impulse) : AsyncCommand
{
	public override object[] ArgumentsValue { get { return [impulse]; } }
	private string impulse = impulse;

	public override async Task Execute()
	{
		if (!Singleton<GameWorld>.Instantiated)
		{
			ConsoleScreen.LogError("Impulse commands only work in-raid.");
			return;
		}

		if (!int.TryParse(impulse, out var impulseValue))
		{
			ConsoleScreen.LogError($"Couldn't parse int value {impulse}");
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
		}
	}
}
