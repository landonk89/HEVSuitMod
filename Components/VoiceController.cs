using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using HarmonyLib;
using HEVSuitMod.Patches;
using HEVSuitMod.Tools;
using HEVSuitMod.Types;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace HEVSuitMod.Components;

public class VoiceController : MonoBehaviour
{
	public VoiceController(IntPtr ptr) : base(ptr)
	{
	}
	private readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(VoiceController).FullName);
	private BetterSource currentVoiceSource;
	public Coroutine sentencePlayer;
	private List<HEVSentence> allSentences;
	public readonly List<HEVSentence> pendingSentences = [];
	private readonly HashSet<IHealthEffect> activeEffects = [];
	private readonly Dictionary<string, float> lastSpokenSentences = [];
	private IHandsController currentHandsController;

	private Action OnShotHandler;
	private Action<Player> PlayerDeadHandler;

	private AssetBundle Assets => HEVSuitMod.Instance.Assets;
	private Flashlight Flashlight => HEVSuitMod.Instance.Flashlight;
	private SentenceParser Parser => HEVSuitMod.Instance.SentenceParser;
	private ActiveHealthController HealthController => GamePlayerOwner.MyPlayer.ActiveHealthController;

#pragma warning disable IDE0051
	private void Awake()
	{
		PlayerDeadHandler = (_) => PlayerDied();
		allSentences = HEVSuitMod.Instance.SentenceParser.allSentences;
	}

	private void Start()
	{
		currentHandsController = GamePlayerOwner.MyPlayer.HandsController;
		HealthController.EffectStartedEvent += EffectStarted;
		HealthController.EffectRemovedEvent += EffectRemoved;
		HealthController.BodyPartDestroyedEvent += BodyPartDestroyed;
		GamePlayerOwner.MyPlayer.OnPlayerDeadOrUnspawn += PlayerDeadHandler;
		GamePlayerOwner.MyPlayer.HandsChangedEvent += HandsChanged;
		Flashlight.BatteryStateChanged += FlashlightCritical;
		InspectChamberPatch.ChamberInspectEvent += ChamberInspectEvent;
		InspectWeaponPatch.WeaponInspectEvent += WeaponInspectEvent;
		RaidTimerPatch.RaidTimerEvent += SayTimeRemaining;
	}

	private void Update()
	{
		if (pendingSentences.Count > 0 && sentencePlayer == null)
			sentencePlayer = StartCoroutine(PlaySentences());

#if DEBUG
		if (Input.GetKeyDown(KeyCode.F12)) // TODO/WIP: Map this to extract/time panel
			SayTime();

		if (Input.GetKeyDown(KeyCode.F11))
			SayTimeRemaining();
#endif
	}

	private void OnDestroy()
	{
		if (sentencePlayer != null)
		{
			currentVoiceSource?.Stop();
			pendingSentences.Clear();
			StopAllCoroutines();
			sentencePlayer = null;
		}

		Player player = GamePlayerOwner.MyPlayer;
		ActiveHealthController health = player?.ActiveHealthController;
		if (health != null)
		{
			health.EffectStartedEvent -= EffectStarted;
			health.EffectRemovedEvent -= EffectRemoved;
			health.BodyPartDestroyedEvent -= BodyPartDestroyed;
		}

		if (player != null)
		{
			player.OnPlayerDeadOrUnspawn -= PlayerDeadHandler;
			player.HandsChangedEvent -= HandsChanged;
		}

		if (Flashlight != null)
			Flashlight.BatteryStateChanged -= FlashlightCritical;

		InspectChamberPatch.ChamberInspectEvent -= ChamberInspectEvent;
		InspectWeaponPatch.WeaponInspectEvent -= WeaponInspectEvent;
		RaidTimerPatch.RaidTimerEvent -= SayTimeRemaining;
	}
#pragma warning restore IDE0051

	// This handles the playback, triggered by Update() when needed
	private IEnumerator PlaySentences()
	{
		while (pendingSentences.Count > 0)
		{
			HEVSentence sentence = pendingSentences[0];
			foreach (HEVAudioClip clip in sentence.Clips)
			{
				yield return new WaitForSeconds(clip.Delay);
				for (int i = 0; i < clip.Loops; i++)
				{
					currentVoiceSource?.Release();
					currentVoiceSource = PlayVoiceClip(clip);
					yield return new WaitForSeconds(clip.Clip.length + clip.Interval);
				}
			}
			pendingSentences.RemoveAt(0);
		}
		sentencePlayer = null;
	}

	// The HEV voice is the suit's own voice — it must be heard by the wearer and never
	// anchored in the world. PlayAtPoint(spatialize: false) only toggles the spatializer
	// component's flag, which the pooled Speech sources don't act on, so the clip stayed
	// spatialized at the position snapshot and didn't follow the player. Borrow the source
	// and force spatialBlend = 0 before playing, the same way PlayNonspatial and the game's
	// own first-person speech (Player.PlaySpeechFromTime) do; with blend 0 the voice plays
	// centered at the listener no matter where the source sits. The world position still
	// matters for environment: ReverbSimpleSource sends the clip through a spatialized reverb
	// child whose room processing is computed at that position, so it must be set on the
	// player (as PlayAtPoint did) or the voice comes out dry.
	private BetterSource PlayVoiceClip(HEVAudioClip clip)
	{
		BetterAudio audio = Singleton<BetterAudio>.Instance;
		BetterSource source = audio.GetSource(BetterAudio.AudioSourceGroupType.Speech);
		if (source == null)
			return null;

		source.Position = GamePlayerOwner.MyPlayer.Position; // reverb child is room-processed here
		source.EnableStereo(stereo: true); // spatialBlend = 0 + forceStereo, before PlayOneShot
		source.SetMixerGroup(audio.ClientPlayerSpeechMixer);
		source.SetPitch(clip.Pitch);
		source.Play(clip.Clip, null, 1f, clip.Volume, forceStereo: true, oneShot: true);
		return source;
	}

	public void PlaySentence(HEVSentence sentence)
	{
		// Cooldown: don't repeat a line the suit just spoke (re-applied bleed effects, repeated
		// weapon inspects, ...). Keyed by identifier so every variant of the same event is covered;
		// recorded at queue time so a second request can't slip in while the first is still pending.
		string key = sentence.Identifier;
		float cooldown = HEVSuitMod.Instance.duplicateSentenceCooldown.Value;
		if (!string.IsNullOrEmpty(key))
		{
			if (lastSpokenSentences.TryGetValue(key, out float lastSpoken) && Time.time - lastSpoken < cooldown)
			{
				log.LogDebug($"Skipped '{key}': spoken {Time.time - lastSpoken:F1}s ago, cooldown is {cooldown:F1}s.");
				return;
			}

			lastSpokenSentences[key] = Time.time;
		}

		if (!pendingSentences.Contains(sentence)) // Don't play the same one again
			pendingSentences.Add(sentence);
	}

	public void PlaySentenceById(string identifier)
	{
		HEVSentence sentence = GetSentenceById(identifier);
		if (sentence == null)
		{
			log.LogError("PlaySentenceById identifier is null!");
			return;
		}

		PlaySentence(sentence);
	}

	private HEVSentence GetSentenceById(string identifier)
	{
		var matches = allSentences.Where(x => x != null && x.Identifier == identifier).ToList();
		if (matches.Count == 0)
		{
			log.LogWarning($"GetSentenceById: No sentence found for identifier '{identifier}'.");
			return null;
		}

		return matches.PickRandom();
	}

	// Currently unused
	private HEVSentence GetNumberSentence(int number)
	{
		// See if we've already generated this number first
		HEVSentence sentence = GetSentenceById(number.ToString());
		if (sentence != null)
			return sentence;

		List<HEVAudioClip> clips = [];
		string[] clipNames = GetNumberClips(number);

		// TODO: Caching all of the number related clips might be better?
		string[] allFiles = Assets.GetAllAssetNames();
		for (int i = 0; i < clipNames.Length; i++)
		{
			string path = $"Assets/sounds/Numbers/{clipNames[i]}.wav";
			// The bundle's asset names and the generated name can disagree on casing (the
			// Numbers folder mixes 'One.wav' with 'zero.wav'), so match case-insensitively
			// and load using the bundle's real name, like SentenceParser does.
			int assetIndex = Array.FindIndex(allFiles, f => f.Equals(path, StringComparison.OrdinalIgnoreCase));
			if (assetIndex < 0)
			{
				log.LogWarning($"GetNumberSentence: missing clip '{path}'.");
				continue;
			}

			// Same UnboxValue behavior as SentenceParser: null means missing, the throw means
			// wrong type; fold both into the skip path.
			AudioClip clip;
			try
			{
				clip = Assets.LoadAsset<AudioClip>(allFiles[assetIndex]);
			}
			catch (InvalidCastException)
			{
				clip = null;
			}
			if (clip == null)
				continue;
			clips.Add(new HEVAudioClip(clip, 1, 0f, 1f, HEVSuitMod.Instance.globalVolume.Value, 0f));
		}

		sentence = new(number.ToString(), clips);
		allSentences.Add(sentence);
		return sentence;
	}

	// Currently unused
	private HEVSentence GetDirectionSentence(int bearing)
	{
		string[] directions = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
		int index = Mathf.FloorToInt((bearing + 22.5f) / 45f) % 8;
		return GetSentenceById(directions[index]);
	}

	private string[] GetNumberClips(int number)
	{
		if (number == 0)
			return ["zero"];

		List<string> clips = [];

		if (number < 0)
		{
			clips.Add("negative");
			number = -number;
		}

		if (number >= 1000)
		{
			int thousands = number / 1000;
			clips.AddRange(GetNumberClips(thousands));
			clips.Add("thousand");
			number %= 1000;
		}

		if (number >= 100)
		{
			int hundreds = number / 100;
			clips.AddRange(GetNumberClips(hundreds));
			clips.Add("hundred");
			number %= 100;
		}

		if (number >= 20)
		{
			int tens = number / 10;
			switch (tens)
			{
				case 2: clips.Add("twenty"); break;
				case 3: clips.Add("thirty"); break;
				case 4: clips.Add("forty"); break;
				case 5: clips.Add("fifty"); break;
				case 6: clips.Add("sixty"); break;
				case 7: clips.Add("seventy"); break;
				case 8: clips.Add("eighty"); break;
				case 9: clips.Add("ninety"); break;
			}
			number %= 10;
		}

		switch (number)
		{
			case 1: clips.Add("one"); break;
			case 2: clips.Add("two"); break;
			case 3: clips.Add("three"); break;
			case 4: clips.Add("four"); break;
			case 5: clips.Add("five"); break;
			case 6: clips.Add("six"); break;
			case 7: clips.Add("seven"); break;
			case 8: clips.Add("eight"); break;
			case 9: clips.Add("nine"); break;
			case 10: clips.Add("ten"); break;
			case 11: clips.Add("eleven"); break;
			case 12: clips.Add("twelve"); break;
			case 13: clips.Add("thirteen"); break;
			case 14: clips.Add("fourteen"); break;
			case 15: clips.Add("fifteen"); break;
			case 16: clips.Add("sixteen"); break;
			case 17: clips.Add("seventeen"); break;
			case 18: clips.Add("eighteen"); break;
			case 19: clips.Add("nineteen"); break;
		}

		return [.. clips];
	}

	public void HandsChanged(IHandsController handsController)
	{
		if (handsController is Player.FirearmController faController)
		{
			Player.FirearmController current = currentHandsController as Player.FirearmController;
			// Nothing was held before this (first draw of the raid), or we came from a
			// non-firearm controller, so there is no previous OnShot subscription to drop.
			if (current != null)
				current.OnShot -= OnShotHandler;
			OnShotHandler = () =>
			{
				// GetCurrentMagazine() is nullable; without the ?? 0 the whole expression
				// becomes null, and "null == 0" is false, so OutOfAmmo would never fire.
				int magazineAmmo = faController.Weapon.GetCurrentMagazine()?.Count ?? 0;
				if (magazineAmmo + faController.Weapon.ChamberAmmoCount == 0)
					PlaySentenceById("OutOfAmmo");
			};
			currentHandsController = faController;
			faController.OnShot += OnShotHandler;
		}
	}

	private void FlashlightCritical(bool critical)
	{
		if (critical)
			PlaySentenceById("FlashlightLow");
	}

	private void SayTime()
	{
		// GameDateTime.Calculate() hands back an Il2CppSystem.DateTime; there is no conversion
		// to System.DateTime, but Hour/Minute read straight off it.
		Il2CppSystem.DateTime time = Singleton<GameWorld>.Instance.GameDateTime.Calculate();
		bool milTime = HEVSuitMod.Instance.milTime.Value;
		string[] hour = GetNumberClips(milTime ? time.Hour : (time.Hour <= 12 ? time.Hour : time.Hour - 12));
		string[] minute = GetNumberClips(time.Minute);
		StringBuilder sentence = new();
		sentence.Append("thetime time/thetimeisnow ");
		for (int i = 0; i < hour.Length; i++) sentence.Append($"[d:0]numbers/{hour[i]} ");
		for (int i = 0; i < minute.Length; i++) sentence.Append($"[d:0]numbers/{minute[i]} ");
		sentence.Append(milTime ? "[d:0]time/hours" : (time.Hour < 12 ? "[d:0]time/am" : "[d:0]time/pm"));
		HEVSentence theTime = Parser.ParseSentence(sentence.ToString());
		PlaySentence(theTime);
	}

	public void SayTimeRemaining()
	{
		if (!Singleton<AbstractGame>.Instantiated)
		{
			log.LogError("GameTimer not found!");
			return;
		}

		// Same countdown the raid timer panel shows — MainTimerPanel is seeded from the
		// session time GameTimer carries at raid start — and reading it here avoids
		// guessing which TimerPanel instance FindFirstObjectByType would return.
		// TODO: Consider adding seconds, maybe subtract a few to compensate for the delay from speaking?
		float secondsLeft = Singleton<AbstractGame>.Instance.GameTimer.EscapeTimeSeconds();
		string[] minutes = GetNumberClips(Mathf.FloorToInt(secondsLeft / 60f));
		StringBuilder sentence = new();
		sentence.Append("timeremaining [l:2,p1.1]fx/fuzz time/timeremaining ");
		for (int i = 0; i < minutes.Length; i++) sentence.Append($"[d:0]numbers/{minutes[i]} ");
		sentence.Append("[d:0.2]Time/Minutes ");
		HEVSentence timeRemaining = Parser.ParseSentence(sentence.ToString());
		PlaySentence(timeRemaining);
	}

	private void PlayerDied()
	{
		if (sentencePlayer != null)
		{
			StopCoroutine(sentencePlayer);
			// StopCoroutine prevents PlaySentences() from ever reaching the sentencePlayer = null
			// at the end of its loop, so clear it here or Update() never restarts playback and the
			// Death sentence queued below would sit in pendingSentences unplayed.
			sentencePlayer = null;
			pendingSentences.Clear();
			currentVoiceSource?.Release();
			currentVoiceSource = null;
		}
		PlaySentenceById("Death");
	}

	private void BodyPartDestroyed(EBodyPart part, EDamageType damageType)
	{
		// There's a chance that a leg can be destroyed but no fracture, so give propital if that happens.
		if (activeEffects.Any(x => x.GetType().Name == "PainKiller"))
			return; // Don't double up

		if (HealthController.IsAlive && (part == EBodyPart.LeftLeg || part == EBodyPart.RightLeg))
			PlaySentenceById("GiveMorphine");
	}

	private void EffectStarted(IHealthEffect effect)
	{
		if (activeEffects.Contains(effect))
		{
			log.LogDebug($"Duplicate effect {effect.GetType().Name}");
			return;
		}

		// Use GetType().Name because IHealthEffect.Type returns a GInterface name instead of the effect class name
		bool handled = false;
		switch (effect.GetType().Name)
		{
			case "Fracture":
				switch (effect.BodyPart)
				{
					case EBodyPart.LeftLeg:
					case EBodyPart.RightLeg:
						// "Major Fracture" because we can't run
						PlaySentenceById("MajorFracture");
						PlaySentenceById("GiveMorphine");
						break;

					case EBodyPart.LeftArm:
					case EBodyPart.RightArm:
						// "Minor Fracture" because a broken arm is no big deal
						PlaySentenceById("MinorFracture");
						break;
				}
				handled = true;
				break;

			case "HeavyBleeding":
				PlaySentenceById("HeavyBleeding");
				PlaySentenceById("GiveTourniquet");
				handled = true;
				break;

			case "LightBleeding":
				PlaySentenceById("LightBleeding");
				PlaySentenceById("GiveBandage"); // FIXME: Doesn't exist yet
				handled = true;
				break;

			case "LowEdgeHealth":
				PlaySentenceById("NearDeath"); // TODO: Better voice line?
				handled = true;
				break;

			case "Pain":
				break;

			case "PainKiller": // Grabbin pills
				handled = true; // Just add so we can keep track
				break;

			case "Intoxication":
				break;

			case "Exhaustion":
				break;

			case "Dehydration":
				break;

			case "RadExposure":
				break;

			case "ZombieInfection":
				break;
		}

		if (handled)
		{
			activeEffects.Add(effect);
			log.LogDebug($"Effect {effect.GetType().Name} added");
		}
	}

	private void EffectRemoved(IHealthEffect effect)
	{
		if (activeEffects.Remove(effect))
			log.LogDebug($"Effect {effect.GetType().Name} removed.");
	}

	public void WeaponInspectEvent()
	{
		if (!HEVSuitMod.Instance.identifyWeapon.Value)
			return;

		// Play sentence with identifier matching held weapon
		string templateId = GamePlayerOwner.MyPlayer.HandsController.Item.StringTemplateId;
		if (templateId == null)
			return;

		PlaySentenceById(templateId);
	}

	public void ChamberInspectEvent()
	{
		if (!HEVSuitMod.Instance.identifyAmmo.Value)
			return;

		// Play sentence with identifier matching ammo in chamber
		if (GamePlayerOwner.MyPlayer.HandsController.Item is not Weapon weapon)
			return;

		if (weapon.ChamberAmmoCount < 1)
			return;

		string templateId = weapon.Chambers[0].ContainedItem.StringTemplateId;
		if (templateId == null)
			return;

		PlaySentenceById(templateId);
	}
}
