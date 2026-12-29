using EFT;
using EFT.Ballistics;
using EFT.InventoryLogic;
using HEVSuitMod.Tools;
using HEVSuitMod.Types;
using System;
using UnityEngine;
using UnityEngine.UI;

namespace HEVSuitMod.Components;

public class HudSuitPowerCounter : MonoBehaviour
{
	public HudSuitPowerCounter(IntPtr ptr) : base(ptr)
	{
	}
	private readonly HudIcon[] suitIcons = new HudIcon[5]; // 3 digits[0,1,2] + fullicon[3] + emptyicon[4]
	private Action<DamageInfo, EBodyPart, float> SuitPowerChangedHandler;
	private Action<Item> VestItemChangedHandler;
	private HudIcon SuitFull => suitIcons[3];
	private HudIcon[] SuitNumbers => [suitIcons[0], suitIcons[1], suitIcons[2]];
	private HudController Hud => HEVSuitMod.Instance.HudController;

#pragma warning disable IDE0051
	private void Awake()
	{
		SuitPowerChangedHandler = (damageInfo, _, _) => SuitPowerChanged(damageInfo);
		VestItemChangedHandler = (_) => SuitPowerChanged(null);

		suitIcons[4] = new(transform.Find("HealthAndSuitPower/SuitIconEmpty").GetComponent<Image>());
		suitIcons[3] = new(transform.Find("HealthAndSuitPower/SuitIconFull").GetComponent<Image>());
		for (int i = 0; i < 3; i++)
			suitIcons[i] = new(transform.Find($"HealthAndSuitPower/SuitPowerValue/Digit{i}").GetComponent<Image>());

		GamePlayerOwner.MyPlayer.BeingHitAction += SuitPowerChangedHandler;
		GamePlayerOwner.MyPlayer.Equipment.GetSlot(EquipmentSlot.TacticalVest).OnAddOrRemoveItem += VestItemChangedHandler;
	}

	private void Start()
	{
		SuitPowerChanged(null);
	}

	private void OnDestroy()
	{
		Player player = GamePlayerOwner.MyPlayer;
		if (player == null)
			return;

		player.BeingHitAction -= SuitPowerChangedHandler;

		// GetSlot can return null once the vest is gone; only unsubscribe if the slot exists.
		var vestSlot = player.Equipment?.GetSlot(EquipmentSlot.TacticalVest);
		if (vestSlot != null)
			vestSlot.OnAddOrRemoveItem -= VestItemChangedHandler;
	}

	private void Update()
	{
		Hud.IconUpdate(suitIcons);
	}
#pragma warning restore IDE0051

	// DamageInfo is an Il2CppValueType — a class in C# terms — so it is already nullable and
	// "DamageInfo?" would only be a nullable annotation (CS8632 with Nullable disabled).
	private void SuitPowerChanged(DamageInfo damageInfo)
	{
		// Suit power = the HEV suit's own armour durability. The suit's template carries
		// MaxDurability > 0 && armorClass > 0, so the Vest ctor attaches Repairable + Buff +
		// ArmorComponent and the suit's armour lives on the suit itself (see
		// Server/db/CustomItems/hevsuit.json). Other tactical-vest items (e.g. a plate
		// carrier) have no own armour, so fall back to summing the armoured children in
		// their slots.
		float currentDurability = 0f, maxDurability = 0f;
		if (!ItemUtils.TryGetEquipment(EquipmentSlot.TacticalVest, out Vest vest))
		{
			SuitFull.Image.fillAmount = 0f;
			Hud.IconSetDigits(SuitNumbers, 0);
			return;
		}

		if (vest.Repairable != null)
		{
			currentDurability = vest.Repairable.Durability;
			maxDurability = vest.Repairable.MaxDurability;
		}
		else
		{
			foreach (Slot slot in vest.Slots)
			{
				if (slot.ContainedItem is not ArmoredEquipment component)
					continue;

				currentDurability += component.Repairable.Durability;
				maxDurability += component.Repairable.MaxDurability;
			}
		}

		// Shouldn't happen, but we don't want the possibility of a divide by zero
		if (maxDurability <= 0f)
		{
			SuitFull.Image.fillAmount = 0f;
			Hud.IconSetDigits(SuitNumbers, 0);
			return;
		}

		int normalized = Mathf.FloorToInt(currentDurability / maxDurability * 100f);
		SuitFull.Image.fillAmount = normalized / 100f;
		Hud.IconSetDigits(SuitNumbers, normalized);
		// DamageInfo is an Il2CppValueType: a class in C# terms, so there is no .Value.
		if (damageInfo == null || damageInfo.DidArmorDamage < 0.01)
			return; // Don't highlight unless it was noticeable

		// HL1 doesn't set suit to red, TODO: check hl1 code to confirm
		Hud.IconFlash(suitIcons);
	}
}
