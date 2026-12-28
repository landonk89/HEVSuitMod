using EFT;
using EFT.Ballistics;
using HEVSuitMod.Types;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace HEVSuitMod.Components;

public class HudDamageIndicators : MonoBehaviour
{
	public HudDamageIndicators(IntPtr ptr) : base(ptr)
	{
	}
	private readonly HudIcon[] indicators = new HudIcon[4]; // Order: Up, Right, Down, Left
	private HudController Hud => HEVSuitMod.Instance.HudController;

	private readonly Dictionary<int, HudIcon[]> directions = [];

#pragma warning disable IDE0051
	private void Awake()
	{
		Image[] indicatorImg = transform.Find("HitIndicators").GetComponentsInChildren<Image>();
		indicators[0] = new(indicatorImg[0], transitionTime: HudController.FADE_TIME);
		indicators[1] = new(indicatorImg[1], transitionTime: HudController.FADE_TIME);
		indicators[2] = new(indicatorImg[2], transitionTime: HudController.FADE_TIME);
		indicators[3] = new(indicatorImg[3], transitionTime: HudController.FADE_TIME);
		foreach (Image image in indicatorImg)
			image.color = Color.clear; // Start transparent

		directions[0] = [indicators[0]]; // Front
		directions[1] = [indicators[0], indicators[1]]; // Front-Right
		directions[2] = [indicators[1]]; // Right
		directions[3] = [indicators[1], indicators[2]]; // Back-Right
		directions[4] = [indicators[2]]; // Back
		directions[5] = [indicators[2], indicators[3]]; // Back-Left
		directions[6] = [indicators[3]]; // Left
		directions[7] = [indicators[3], indicators[0]]; // Front-Left

		GamePlayerOwner.MyPlayer.BeingHitAction += OnPlayerHit;
	}

	private void OnDestroy()
	{
		Player player = GamePlayerOwner.MyPlayer;
		player?.BeingHitAction -= OnPlayerHit;
	}

	private void Update()
	{
		// Unique State update, don't use IconUpdate
		bool allInactive = true;
		foreach (HudIcon indicator in indicators)
		{
			if (indicator.State != EHudIconState.Inactive)
			{
				allInactive = false;
				break;
			}
		}

		if (allInactive)
			return; // Only proceed if any indicators are active

		foreach (HudIcon indicator in indicators)
		{
			if (indicator.State != EHudIconState.Active)
				continue;

			indicator.Timer += Time.deltaTime;
			if (indicator.Timer >= indicator.TransitionTime)
			{
				indicator.Timer = 0f;
				indicator.Image.color = Color.clear;
				indicator.State = EHudIconState.Inactive;
				continue;
			}

			float t = indicator.Timer / indicator.TransitionTime;
			indicator.Image.color = Color.Lerp(Hud.damageIndicatorColor, Color.clear, t);
		}
	}
#pragma warning restore IDE0051

	private void OnPlayerHit(DamageInfo damageInfo, EBodyPart bodyPart, float damage)
	{
		Vector3 lookDir = GamePlayerOwner.MyPlayer.LookDirection.normalized;
		Vector3 localDir = Quaternion.Inverse(Quaternion.LookRotation(lookDir)) * -damageInfo.Direction;
		localDir.y = 0;

		// No usable direction (zero vector — e.g. damage with no directional source): flash all
		// four indicators like Half-Life does instead of defaulting to front. The magnitude
		// check is NaN-safe too; NaN would otherwise index Directions out of range below.
		float sqrMagnitude = localDir.sqrMagnitude;
		if (!float.IsFinite(sqrMagnitude) || sqrMagnitude <= 0f)
		{
			foreach (HudIcon indicator in indicators)
			{
				indicator.Timer = 0f; // In case it's already active, reset Timer
				indicator.State = EHudIconState.Active;
			}

			return;
		}

		localDir.Normalize();

		// Get angle in degrees (0 = front, 90 = right, 180 = back, 270 = left)
		float angle = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
		if (angle < 0) angle += 360f;

		// Decide which hit indicators to show based on angle
		int dirIndex = Mathf.FloorToInt((angle + 22.5f) % 360f / 45f);
		foreach (var indicator in directions[dirIndex])
		{
			indicator.Timer = 0f; // In case it's already active, reset Timer
			indicator.State = EHudIconState.Active;
		}
	}
}
