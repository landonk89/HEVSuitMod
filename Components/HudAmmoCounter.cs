using BepInEx.Logging;
using EFT;
using EFT.InventoryLogic;
using HEVSuitMod.Types;
using System;
using UnityEngine;
using UnityEngine.UI;

namespace HEVSuitMod.Components;

public class HudAmmoCounter : MonoBehaviour
{
	public HudAmmoCounter(IntPtr ptr) : base(ptr)
	{
	}
	private readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(HudAmmoCounter).FullName);
	private readonly HudIcon[] ammoIcons = new HudIcon[4]; // 3 digits[0,1,2] + icon[3]
	private IHandsController currentHandsController;
	private int lastAmmoCount = -1; // Count-diff poll; these reload flows commit without firing hookable events

	private Action OnShotHandler;
	private Action<Item> OnMagChangedHandler;

	private HudIcon[] AmmoNumbers => [ammoIcons[0], ammoIcons[1], ammoIcons[2]];
	private HudController Hud => HEVSuitMod.Instance.HudController;

#pragma warning disable IDE0051
	private void Awake()
	{
		currentHandsController = GamePlayerOwner.MyPlayer.HandsController;
		OnMagChangedHandler = (_) => AmmoChanged(currentHandsController);
		OnShotHandler = () => AmmoChanged(currentHandsController);
		GamePlayerOwner.MyPlayer.HandsChangedEvent += HandsChanged;
		ammoIcons[3] = new(transform.Find("AmmoCounter/Icon").GetComponent<Image>());
		for (int i = 0; i < 3; i++)
			ammoIcons[i] = new(transform.Find($"AmmoCounter/Value/Digit{i}").GetComponent<Image>());
	}

	private void OnDestroy()
	{
		Player player = GamePlayerOwner.MyPlayer;
		if (player != null)
			player.HandsChangedEvent -= HandsChanged;

		// HandsChanged only fires on a weapon swap. If this component is destroyed while a
		// firearm is still held, these handlers would stay attached to the live controller.
		if (currentHandsController is Player.FirearmController current)
		{
			current.OnShot -= OnShotHandler;
			current.OnReadyToOperate -= AmmoChanged;
			current.Weapon.GetMagazineSlot()?.OnAddOrRemoveItem -= OnMagChangedHandler;
		}
	}

	private void Update()
	{
		Hud.IconUpdate(ammoIcons);
		if (Time.time % HudController.FLASH_TIME < Time.deltaTime && ammoIcons[0].Critical)
			Hud.IconFlash(ammoIcons);

		// Clip/single-load/cylinder reloads commit rounds to camora/chamber slots without raising
		// any event we can subscribe to, so watch the count itself and refresh when it moves.
		if (currentHandsController is Player.FirearmController fa &&
			fa.Weapon.ChamberAmmoCount + fa.Weapon.GetCurrentMagazineCount() != lastAmmoCount)
			AmmoChanged(fa);
	}
#pragma warning restore IDE0051

	public void HandsChanged(IHandsController handsController)
	{
		if (currentHandsController is Player.FirearmController current)
		{
			current.OnShot -= OnShotHandler;
			current.OnReadyToOperate -= AmmoChanged;
			current.Weapon.GetMagazineSlot()?.OnAddOrRemoveItem -= OnMagChangedHandler;
		}

		if (handsController is Player.FirearmController faController)
		{
			OnShotHandler = () => AmmoChanged(faController);

			faController.OnShot += OnShotHandler;
			faController.OnReadyToOperate += AmmoChanged;
			faController.Weapon.GetMagazineSlot()?.OnAddOrRemoveItem += OnMagChangedHandler;

			currentHandsController = faController;
			AmmoChanged(faController);
		}
		else
		{
			currentHandsController = handsController;
			AmmoChanged(null);
		}
	}

	public void AmmoChanged(IHandsController handsController)
	{
		if (handsController == null || handsController.Item is not Weapon weapon)
		{
			Hud.IconSetDigits(AmmoNumbers, 0);
			Hud.IconSetCritical(ammoIcons, true);
			Hud.IconFlash(ammoIcons);
			lastAmmoCount = 0;
			return;
		}

		int maxAmmo = weapon.Chambers.Length + weapon.GetMaxMagazineCount();
		int ammoCount = weapon.ChamberAmmoCount + weapon.GetCurrentMagazineCount();
		lastAmmoCount = ammoCount;
		float ammoRatio = maxAmmo > 0 ? (float)ammoCount / maxAmmo : 0f;
		bool critical = ammoRatio <= HudController.AMMO_RATIO_CRITICAL;
		log.LogDebug($"AmmoChanged: maxAmmo {maxAmmo}, ammoCount {ammoCount}, ammoRatio {ammoRatio}");
		Hud.IconSetDigits(AmmoNumbers, ammoCount);
		Hud.IconSetCritical(ammoIcons, critical);
		Hud.IconFlash(ammoIcons);
	}
}
