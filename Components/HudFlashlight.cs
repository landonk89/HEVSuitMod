using HEVSuitMod.Types;
using System;
using UnityEngine;
using UnityEngine.UI;

namespace HEVSuitMod.Components;

public class HudFlashlight : MonoBehaviour
{
	public HudFlashlight(IntPtr ptr) : base(ptr)
	{
	}
	private readonly HudIcon[] flashlightIcons = new HudIcon[3];
	private HudIcon FullIcon => flashlightIcons[1];
	private HudIcon BeamIcon => flashlightIcons[2];
	private HudController Hud => HEVSuitMod.Instance.HudController;
	private Flashlight Flashlight => HEVSuitMod.Instance.Flashlight;
	// fillAmount writes dirty the canvas; battery drifts far below a visible step per
	// frame (~0.0002/frame at drain rate), so only propagate changes of half a percent+.
	private float lastAppliedLevel = -1f;
	private const float LEVEL_UPDATE_EPSILON = 0.005f;

#pragma warning disable IDE0051
	private void Awake()
	{
		flashlightIcons[0] = new(transform.Find("Flashlight/IconEmpty").GetComponent<Image>());
		flashlightIcons[1] = new(transform.Find("Flashlight/IconFull").GetComponent<Image>());
		flashlightIcons[2] = new(transform.Find("Flashlight/Beam").GetComponent<Image>());
		BeamIcon.Image.enabled = false; // start off and full battery
		FullIcon.Image.fillAmount = 1f;
		Flashlight.Toggled += FlashlightToggled;
		Flashlight.BatteryUpdate += SetBatteryLevel;
		Flashlight.BatteryStateChanged += SetBatteryCritical;
	}

	private void OnDestroy()
	{
		Flashlight.Toggled -= FlashlightToggled;
		Flashlight.BatteryUpdate -= SetBatteryLevel;
		Flashlight.BatteryStateChanged -= SetBatteryCritical;
	}

	private void Update()
	{
		Hud.IconUpdate(flashlightIcons);
	}
#pragma warning restore IDE0051

	private void FlashlightToggled(bool turnedOn)
	{
		BeamIcon.Image.enabled = turnedOn;
		if (turnedOn)
			Hud.IconActivate(flashlightIcons);
		else
			Hud.IconDeactivate(flashlightIcons);
	}

	private void SetBatteryLevel(float level)
	{
		if (Mathf.Abs(level - lastAppliedLevel) < LEVEL_UPDATE_EPSILON)
			return;

		lastAppliedLevel = level;
		FullIcon.Image.fillAmount = level;
	}

	private void SetBatteryCritical(bool critical)
	{
		Hud.IconSetCritical(flashlightIcons, critical);
	}
}
