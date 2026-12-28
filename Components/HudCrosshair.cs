using EFT;
using EFT.CameraControl;
using HEVSuitMod.Types;
using System;
using UnityEngine;
using UnityEngine.UI;

namespace HEVSuitMod.Components;

public class HudCrosshair : MonoBehaviour
{
	public HudCrosshair(IntPtr ptr) : base(ptr)
	{
	}
	//private readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(HudCrosshair).FullName);
	private Player.FirearmController currentFirearm;
	// Cached across frames: the on-target check runs every frame, but the hit
	// collider rarely changes between frames.
	private Collider lastHitCollider;
	private IPlayer lastHitPlayer;
	private HudIcon crosshair;
	private HudIcon crosshairOnTarget;
	private Camera camera;
	private Canvas rootCanvas;
	private readonly int layerMask = LayersMaskController.PlayerCollisionsMask | LayersMaskController.HitColliderMask; //537136073

	private HudController Hud => HEVSuitMod.Instance.HudController;

#pragma warning disable IDE0051
	private void Awake()
	{
		crosshair = new(transform.Find("Crosshair").GetComponent<Image>());
		crosshair.Image.enabled = false;
		crosshairOnTarget = new(crosshair.Image.transform.Find("OnTarget").GetComponent<Image>());
		crosshairOnTarget.Image.enabled = false;

		if (GamePlayerOwner.MyPlayer.HandsController is Player.FirearmController faController)
			currentFirearm = faController; // Only set if it's a gun

		GamePlayerOwner.MyPlayer.HandsChangedEvent += HandsChanged;
		currentFirearm?.OnAimingChanged += AimingChanged;
		camera = CameraManager.Instance.Camera;
		rootCanvas = crosshair.Image.GetComponentInParent<Canvas>().rootCanvas;
		SetEquippedState();
	}

	private void OnDestroy()
	{
		Player player = GamePlayerOwner.MyPlayer;
		if (player != null)
			player.HandsChangedEvent -= HandsChanged;

		// Subscribed in Awake/HandsChanged; without this a destroyed crosshair keeps
		// receiving aim events from the firearm it was attached to.
		currentFirearm?.OnAimingChanged -= AimingChanged;
	}

	private void Update()
	{
		// Fade it out if we're ADS, fade back in when not ADS
		// Don't fade the OnTarget one though since it's not really in the way
		switch (crosshair.State)
		{
			case EHudIconState.Activate:
				if (Hud.UpdateTransition(crosshair, HudController.FADE_TIME, Color.white))
				{
					crosshair.State = EHudIconState.Active;
					crosshairOnTarget.State = EHudIconState.Active;
				}
				break;

			case EHudIconState.Deactivate:
				if (Hud.UpdateTransition(crosshair, HudController.FADE_TIME, Color.clear))
				{
					crosshair.State = EHudIconState.Inactive;
					crosshairOnTarget.State = EHudIconState.Inactive;
				}
				break;
		}

		if (currentFirearm == null)
			return;

		// Our crosshair shows where the bullet will hit instead of being centered all the time
		if (Physics.Raycast(currentFirearm.FireportPosition, currentFirearm.WeaponDirection, out RaycastHit hit, 1024f, layerMask))
			SetCrosshairPosition(hit.point);
		else
			SetCrosshairPosition(currentFirearm.FireportPosition + currentFirearm.WeaponDirection * 1024f);

		// If we are aiming at a player/bot, activate the 'on target' indicator
		if (hit.collider != lastHitCollider)
		{
			lastHitCollider = hit.collider;
			lastHitPlayer = hit.collider?.GetComponentInParent<IPlayer>();
		}
		crosshairOnTarget.Image.enabled = lastHitPlayer != null;
	}

	// The game camera renders at a resolution scale < 1 (e.g. 67%: camPix 1707x960
	// on a 2560x1440 display), so WorldToScreenPoint returns render target pixels,
	// not display pixels; remap through the camera pixel rect first, then convert
	// to canvas local units with ScreenPointToLocalPointInRectangle.
	private void SetCrosshairPosition(Vector3 worldPoint)
	{
		Vector3 screen = camera.WorldToScreenPoint(worldPoint);
		Rect pixelRect = camera.pixelRect;
		Vector2 screenPx = new(
			(screen.x - pixelRect.x) / pixelRect.width * Screen.width,
			(screen.y - pixelRect.y) / pixelRect.height * Screen.height);
		Camera canvasCamera = rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : rootCanvas.worldCamera;
		if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)rootCanvas.transform, screenPx, canvasCamera, out Vector2 local))
			crosshair.Image.rectTransform.localPosition = new Vector3(local.x, local.y, 0f);
	}
#pragma warning restore IDE0051

	private void AimingChanged(bool aiming)
	{
		EHudIconState newState = aiming ? EHudIconState.Deactivate : EHudIconState.Activate;
		Hud.StartTransition(crosshair, newState);
		Hud.StartTransition(crosshairOnTarget, newState);
	}

	private void HandsChanged(IHandsController controller)
	{
		currentFirearm?.OnAimingChanged -= AimingChanged;
		if (controller is Player.FirearmController faController)
		{
			faController.OnAimingChanged += AimingChanged;
			currentFirearm = faController;
			SetEquippedState();
		}
		else
		{
			currentFirearm = null;
			crosshair.Image.enabled = false;
			crosshairOnTarget.Image.enabled = false;
		}
	}

	// Sync visibility and state to the equipped firearm's current aiming state.
	// The OnAimingChanged event never fires for the state the weapon was already
	// in when equipped, so without this the crosshair can get stuck faded out.
	private void SetEquippedState()
	{
		if (currentFirearm == null)
			return;

		bool aiming = currentFirearm.IsAiming;
		crosshair.Image.enabled = !aiming;
		if (!aiming)
			crosshair.Image.color = Color.white;
		EHudIconState state = aiming ? EHudIconState.Inactive : EHudIconState.Active;
		crosshair.State = state;
		crosshairOnTarget.State = state;
	}
}
