using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.Utilities;
using HEVSuitMod.Patches;
using HEVSuitMod.Tools;
using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HEVSuitMod.Components;

public class HudWeaponSelection : MonoBehaviour
{
	public HudWeaponSelection(IntPtr ptr) : base(ptr)
	{
	}
	private class WeaponSelection
	{
		public GameObject selectedImg;
		public GameObject inactiveImg;
		public GameObject expander;
		public TextMeshProUGUI name;
		public Image icon;
		public Image ammoLevel;
	}

	public enum EItemSlot
	{
		Holster,
		Primary,
		Secondary,
		Scabbard,
		None = -1
	}

	private const float DISPLAY_TIME = 3.0f; // Seconds to display the weapon selection UI
	private const int NUM_WEAPONS = 4; // NOTENOTE: Update if more slots are added (like quickslots)

	//private readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(HudWeaponSelection).FullName);
	private GameObject weaponSelectionUI;
	private AudioClip selectClip;
	private readonly WeaponSelection[] weapons = new WeaponSelection[NUM_WEAPONS];
	private float activeTimer = 0f;
	// Weapons whose HUD icons the game is still generating; Update() retries them each frame until
	// GetItemSprite returns the sprite or its timeout falls back to the "What" placeholder.
	private readonly List<(Item weapon, WeaponSelection selection)> pendingIcons = [];

	private Action<Item> HolsterChangedHandler;
	private Action<Item> PrimaryChangedHandler;
	private Action<Item> SecondaryChangedHandler;
	private Action<Item> ScabbardChangedHandler;

	private AssetBundle Assets => HEVSuitMod.Instance.Assets;
	private HudController Hud => HEVSuitMod.Instance.HudController;
	private Slot Holster => GamePlayerOwner.MyPlayer.Equipment.GetSlot(EquipmentSlot.Holster);
	private Slot Primary => GamePlayerOwner.MyPlayer.Equipment.GetSlot(EquipmentSlot.FirstPrimaryWeapon);
	private Slot Secondary => GamePlayerOwner.MyPlayer.Equipment.GetSlot(EquipmentSlot.SecondPrimaryWeapon);
	private Slot Scabbard => GamePlayerOwner.MyPlayer.Equipment.GetSlot(EquipmentSlot.Scabbard);

	private Dictionary<EItemSlot, Slot> SlotMap => new()
	{
		{ EItemSlot.Holster, Holster },
		{ EItemSlot.Primary, Primary },
		{ EItemSlot.Secondary, Secondary },
		{ EItemSlot.Scabbard, Scabbard }
	};

#pragma warning disable IDE0051
	private void Awake()
	{
		// TODO: quick slots
		HolsterChangedHandler = (item) => OnWeaponChanged(item, weapons[(int)EItemSlot.Holster]);
		PrimaryChangedHandler = (item) => OnWeaponChanged(item, weapons[(int)EItemSlot.Primary]);
		SecondaryChangedHandler = (item) => OnWeaponChanged(item, weapons[(int)EItemSlot.Secondary]);
		ScabbardChangedHandler = (item) => OnWeaponChanged(item, weapons[(int)EItemSlot.Scabbard]);

		selectClip = Assets.LoadAsset<AudioClip>("Assets/sounds/fx/wpn_moveselect.wav");
		weaponSelectionUI = transform.Find("WeaponSelection").gameObject;
		var allTransforms = weaponSelectionUI.GetComponentsInChildren<Transform>(true).ToDictionary(t => t.GetRelativePath(weaponSelectionUI.transform), t => t);
		for (int i = 0; i < NUM_WEAPONS; i++)
		{
			weapons[i] = new WeaponSelection
			{
				selectedImg = allTransforms[$"{i}/WeaponActive"].gameObject,
				inactiveImg = allTransforms[$"{i}/WeaponInactive"].gameObject,
				expander = allTransforms[$"Expander{i}"].gameObject,
				name = allTransforms[$"{i}/WeaponActive/WeaponName"].GetComponent<TextMeshProUGUI>(),
				icon = allTransforms[$"{i}/WeaponActive/Gun"].GetComponent<Image>(),
				ammoLevel = allTransforms[$"{i}/WeaponActive/AmmoBarFull"].GetComponent<Image>()
			};
		}
	}

	private void Start()
	{
		weaponSelectionUI.SetActive(false); // Start hidden
		SelectWeaponPatch.SelectionEvent += SelectWeapon;
		Holster.OnAddOrRemoveItem += HolsterChangedHandler;
		Primary.OnAddOrRemoveItem += PrimaryChangedHandler;
		Secondary.OnAddOrRemoveItem += SecondaryChangedHandler;
		Scabbard.OnAddOrRemoveItem += ScabbardChangedHandler;

		for (int i = 0; i < NUM_WEAPONS; i++)
			OnWeaponChanged(SlotMap[(EItemSlot)i].ContainedItem, weapons[i]);
	}

	private void OnDestroy()
	{
		SelectWeaponPatch.SelectionEvent -= SelectWeapon;

		// At teardown the player and its equipment may already be gone; the slot properties
		// dereference MyPlayer.Equipment, so bail instead of throwing an NRE.
		if (GamePlayerOwner.MyPlayer?.Equipment == null)
			return;

		Holster.OnAddOrRemoveItem -= HolsterChangedHandler;
		Primary.OnAddOrRemoveItem -= PrimaryChangedHandler;
		Secondary.OnAddOrRemoveItem -= SecondaryChangedHandler;
		Scabbard.OnAddOrRemoveItem -= ScabbardChangedHandler;
	}

	private void OnWeaponChanged(Item weapon, WeaponSelection selection)
	{
		selection.name.text = weapon != null ? weapon.ShortName.Localized() : "Error";
		pendingIcons.RemoveAll(p => p.selection == selection); // Slot changed again; drop any stale icon retry
		Sprite sprite = weapon != null ? Hud.GetItemSprite(weapon, new IntVec2(5, 2)) : ResourcesCache.Pop<Sprite>("What");
		if (sprite != null)
			selection.icon.sprite = sprite;
		else
			pendingIcons.Add((weapon, selection)); // Icon still generating; Update() will fill it in
	}

	void Update()
	{
		if (activeTimer > 0f)
		{
			activeTimer -= Time.deltaTime;
			if (activeTimer <= 0f)
				weaponSelectionUI.SetActive(false);
		}

		for (int i = pendingIcons.Count - 1; i >= 0; i--)
		{
			Sprite ready = Hud.GetItemSprite(pendingIcons[i].weapon, new IntVec2(5, 2));
			if (ready == null)
				continue;

			pendingIcons[i].selection.icon.sprite = ready;
			pendingIcons.RemoveAt(i);
		}
	}
#pragma warning restore IDE0051

	private void SelectWeapon(EItemSlot index)
	{
		weaponSelectionUI.SetActive(true);
		BetterAudio audio = Singleton<BetterAudio>.Instance;
		audio.PlayNonspatial(selectClip, BetterAudio.AudioSourceGroupType.Character, 0f, 0.5f, audio.ClientPlayerMovementMixer);
		activeTimer = DISPLAY_TIME;
		for (int i = 0; i < NUM_WEAPONS; i++)
		{
			Item item = SlotMap[(EItemSlot)i].ContainedItem;
			if (i != (int)index || item == null) // Not selected
			{
				weapons[i].expander.SetActive(false);
				weapons[i].inactiveImg.SetActive(true);
				weapons[i].selectedImg.SetActive(false);
			}
			else // Selected
			{
				weapons[i].expander.SetActive(true);
				weapons[i].inactiveImg.SetActive(false);
				weapons[i].selectedImg.SetActive(true);
				// TODO: Won't work for weapons that don't use mags like double barrel or mp18
				float ammoFill = 0f;
				if (item is Weapon weapon)
				{
					int maxAmmo = weapon.GetMaxMagazineCount();
					ammoFill = maxAmmo > 0 ? (float)weapon.GetCurrentMagazineCount() / maxAmmo : 0f;
				}
				weapons[i].ammoLevel.fillAmount = ammoFill;
			}
		}
	}
}
