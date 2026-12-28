using EFT;
using EFT.InventoryLogic;
using HEVSuitMod.Patches;
using HEVSuitMod.Types;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace HEVSuitMod.Components;

public class HudItemPickups : MonoBehaviour
{
	public HudItemPickups(IntPtr ptr) : base(ptr)
	{
	}
	//private readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(HudItemPickups).FullName);
	private Transform iconArea;
	private readonly List<HudIcon> activeIcons = [];
	private readonly List<(HudIcon icon, Item item)> pendingIcons = [];
	private HudController Hud => HEVSuitMod.Instance.HudController;

#pragma warning disable IDE0051
	private void Awake()
	{
		iconArea = transform.Find("RightNotifyArea");
		PickupLootPatch.PickupLootEvent += Notification;
	}

	private void Update()
	{
#if DEBUG // Testing right side notifications
		if (Input.GetKeyDown(KeyCode.F11))
			Notification(GamePlayerOwner.MyPlayer.LastEquippedWeaponOrKnifeItem);
#endif
		if (activeIcons.Count > 0)
			Hud.IconUpdate([.. activeIcons]); // Handle normally until inactive

		// First pickup of an item kicks off async icon generation; fill in the sprite when ready.
		// Backward iteration allows removals without copying the list first.
		for (int i = pendingIcons.Count - 1; i >= 0; i--)
		{
			var (icon, item) = pendingIcons[i];
			Sprite ready = Hud.GetItemSprite(item, new(1, 1));
			if (ready == null)
				continue;

			icon.Image.sprite = ready;
			icon.Image.enabled = true;
			pendingIcons.RemoveAt(i);
		}

		// Idle for a sec and fade away once inactive
		for (int i = activeIcons.Count - 1; i >= 0; i--)
		{
			HudIcon icon = activeIcons[i];
			if (icon.State != EHudIconState.Inactive)
				continue;

			icon.Timer += Time.deltaTime;
			if (icon.Timer >= HudController.NOTIFY_STAY_TIME)
			{
				float t = (icon.Timer - icon.TransitionTime) / icon.TransitionTime;
				icon.Image.color = Color.Lerp(Hud.hudColor, Color.clear, t);
				if (t >= 1f)
				{
					activeIcons.RemoveAt(i);
					pendingIcons.RemoveAll(p => p.icon == icon);
					Destroy(icon.Image.gameObject);
				}
			}
		}
	}

	private void OnDestroy()
	{
		PickupLootPatch.PickupLootEvent -= Notification;
	}
#pragma warning restore IDE0051

	private void Notification(Item item)
	{
		GameObject iconObj = new("icon");
		iconObj.transform.parent = iconArea;
		Image iconImage = iconObj.AddComponent<Image>();
		iconImage.preserveAspect = true;
		iconImage.sprite = Hud.GetItemSprite(item, new(1, 1));
		iconImage.enabled = iconImage.sprite != null; // Sprite may still be generating, Update() fills it in
		iconImage.color = Hud.hudColorActive;
		HudIcon icon = new(iconImage, transitionTime: HudController.NOTIFY_FLASH_TIME, state: EHudIconState.Deactivate); // Starts bright, fades to normal
		activeIcons.Add(icon);

		if (iconImage.sprite == null)
			pendingIcons.Add((icon, item));

		if (activeIcons.Count > HudController.MAX_NOTIFY_ICONS)
		{
			HudIcon oldest = activeIcons[0];
			Destroy(oldest.Image.gameObject);
			activeIcons.RemoveAt(0);
			pendingIcons.RemoveAll(p => p.icon == oldest);
		}
	}
}
