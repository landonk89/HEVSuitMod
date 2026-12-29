using BepInEx;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using EFT.UI;
using HEVSuitMod.Components;
using HEVSuitMod.Patches;
using HEVSuitMod.Tools;
using SPTushonka.Reflection.Commands;
using System.IO;
using UnityEngine;

namespace HEVSuitMod;

[BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
public class HEVSuitMod : BasePlugin
{
	public const float DEFAULT_PLAYBACK_DELAY = 0.25f;
	private const string SETTINGS_SECTION_GENERAL = "General Settings";
	private readonly string bundlePath = Path.Combine(BepInEx.Paths.PluginPath, PluginInfo.PLUGIN_NAME, "hevsuit.bundle");

	public static HEVSuitMod Instance { get; private set; }

	public AssetBundle Assets { get; private set; }
	public GameObject ComponentContainer { get; private set; }
	public SentenceParser SentenceParser { get; private set; }
	public VoiceController VoiceController { get; private set; }
	public HudController HudController { get; private set; }
	public Flashlight Flashlight { get; private set; }
	public MedicalController MedicalController { get; private set; }

	public ConfigEntry<KeyboardShortcut> flashlightKey;
	public ConfigEntry<float> globalVolume;
	public ConfigEntry<float> duplicateSentenceCooldown;
	public ConfigEntry<bool> identifyWeapon;
	public ConfigEntry<bool> identifyAmmo;
	public ConfigEntry<bool> milTime;

	// BepInEx 6's BasePlugin is not a Unity object: there is no Awake/Update lifecycle here,
	// so everything that used to happen in Awake happens in Load(). The Debug-only Update
	// loop lives in DebugInputController, added as a real MonoBehaviour below.
	public override void Load()
	{
		if (Instance != null)
		{
			Log.LogFatal($"Attempted to create duplicate instance of {PluginInfo.PLUGIN_NAME}");
			return;
		}

		Log.LogInfo($"Plugin {PluginInfo.PLUGIN_NAME} is loaded!");
		Assets = AssetBundle.LoadFromFile(bundlePath);
		if (Assets == null)
		{
			Log.LogFatal($"Couldn't load assetbundle, please reinstall {PluginInfo.PLUGIN_NAME}");
			return;
		}

		// Config stuff
		flashlightKey = Config.Bind(
			SETTINGS_SECTION_GENERAL,
			"Flashlight key",
			new KeyboardShortcut(KeyCode.J),
			"What key toggles the HEV flashlight"
		);

		globalVolume = Config.Bind(
			SETTINGS_SECTION_GENERAL,
			"Volume",
			1.0f,
			new ConfigDescription("Volume", new AcceptableValueRange<float>(0f, 1f))
		);

		duplicateSentenceCooldown = Config.Bind(
			SETTINGS_SECTION_GENERAL,
			"Duplicate sentence cooldown",
			10.0f,
			"Don't play the same voice line more than once within this amount of time (seconds)"
		);

		identifyWeapon = Config.Bind(
			SETTINGS_SECTION_GENERAL,
			"Speak weapon name on inspect",
			false,
			"HEV will speak the name of your weapon when you inspect it."
		);

		identifyAmmo = Config.Bind(
			SETTINGS_SECTION_GENERAL,
			"Speak ammo name on chamber check",
			false,
			"HEV will speak the name of the ammo type in your weapon's chamber when you check it."
		);

		milTime = Config.Bind(
			SETTINGS_SECTION_GENERAL,
			"Use 24 hour time instead of AM/PM",
			false,
			"Anywhere the time is spoken or displayed, use 24 hour time instead of AM/PM"
		);

		// Parse sentences file for the voicecontroller.
		SentenceParser = new SentenceParser(Assets, globalVolume.Value);

		// Enable patches
		new GameStartedPatch().Enable();
		new GameEndedPatch().Enable();
		new InspectWeaponPatch().Enable();
		new InspectChamberPatch().Enable();
		new SelectWeaponPatch().Enable();
		new RaidTimerPatch().Enable();
		new PickupLootPatch().Enable();
		new BodyPartProtectionPatch().Enable();
		new PlayerKillPatch().Enable();
		new SuitRigLayoutPatch().Enable();

		// Register console commands. SPT 5.0's own [ConsoleCommand] attribute is an IL2CPP
		// attribute that managed methods can't carry, so mods go through SPTushonka's
		// registry instead: it scans a type for managed [ConsoleCommand] static methods.
		ConsoleCommandRegistry.Initialise();
		// RegisterCommandGroup takes a Type, not a type argument: the registry reflects over
		// the type's static methods, and a generic type parameter can't be a type argument here.
		ConsoleCommandRegistry.RegisterCommandGroup(typeof(ImpulseCommands));

		// Only publish the singleton once everything above has succeeded, so a failed
		// load can never leave a non-null Instance with null Assets behind.
		Instance = this;

#if DEBUG
		AddComponent<DebugInputController>();
#endif
	}

	public void OnGameStarted()
	{
		ComponentContainer = new(PluginInfo.PLUGIN_NAME);
		VoiceController = ComponentContainer.AddComponent<VoiceController>();
		Flashlight = ComponentContainer.AddComponent<Flashlight>();
		HudController = ComponentContainer.AddComponent<HudController>();
		MedicalController = ComponentContainer.AddComponent<MedicalController>();
	}

	public void OnGameEnded()
	{
		// BasePlugin is not a Unity object, so there is no inherited Destroy to call.
		UnityEngine.Object.Destroy(VoiceController);
		UnityEngine.Object.Destroy(Flashlight);
		UnityEngine.Object.Destroy(HudController);
		UnityEngine.Object.Destroy(MedicalController);
		UnityEngine.Object.Destroy(ComponentContainer);
	}
}