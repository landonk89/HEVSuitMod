using System.Collections;
using System.Reflection;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using HarmonyLib;
using HEVSuitMod.Tools;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using UnityEngine.UI;
using Grid = EFT.InventoryLogic.Grid;

namespace HEVSuitMod.Patches;

/// <summary>
/// Fixes the HEV suit's rig-card pouch layout. The suit inherits Strandhogg's
/// RigLayoutName, whose layout prefab (a TemplatedGridsView) anchors every pouch GridView at
/// a fixed position sized for the original 1x3/1x1/2x2 grids; the suit's expanded grids
/// (2x4/2x2/3x3) render from those same anchors and overlap each other. GridView sizes
/// itself to its bound grid automatically (63px cells — ItemViewFactory.GetCellPixelSize),
/// so only the positions need overriding.
///
/// The repositioning hooks ContainedGridsView.Show's binding overload — the one that assigns
/// GridViews and pairs them with the item's grids — not CreateGrids: CreateGrids only
/// instantiates the raw prefab, whose GridViews are still unset until Show runs. Every rig
/// card surface (GridWindow, SearchableItemView, hideout transfer screens) binds through it.
///
/// Packed grids are taller and wider than the prefab's baked rect, so the patch also grows the
/// rect around them: on the equipment screen the rig slot-view row (whose height stacks the
/// pockets/backpack/secured rows) and on the GridWindow surface the window chrome, which fits
/// around the card through a LayoutElement the root's VL+CSF enforces. A vanilla settle pass
/// rewrites both after Show, so every fix is re-asserted for a few seconds.
/// </summary>
internal class SuitRigLayoutPatch : ModulePatch
{
	private static readonly BepInEx.Logging.ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(SuitRigLayoutPatch).FullName);

	// One-time confirmation that the postfix fires and repositioned the suit's views.
	private static bool _layoutLogged;

	// Cell size in pixels; must match ItemViewFactory.GetCellPixelSize (w * 63 + 1).
	private const float CellPixels = 63f;

	// Spacing between neighbouring pouches.
	private const float PouchGap = 10f;

	// Rows wrap past this width, keeping the card about as wide as the original layout.
	private const float MaxRowWidth = 420f;

	protected override MethodBase GetTargetMethod()
	{
		// "Show" is overloaded; resolve the binding overload by its exact parameter list.
		return AccessTools.Method(typeof(ContainedGridsView), "Show", new[]
		{
			typeof(CompoundItem),
			typeof(ItemContext),
			typeof(Il2CppReferenceArray<GridView>),
			typeof(Il2CppReferenceArray<SlotView>),
			typeof(ItemController),
			typeof(FilterPanel),
			typeof(ItemUiContext),
			typeof(bool)
		});
	}

	[PatchPostfix]
	private static void Postfix(CompoundItem compoundItem, Il2CppReferenceArray<GridView> gridViews, ContainedGridsView __instance)
	{
		if (compoundItem == null || gridViews == null || compoundItem.StringTemplateId != CheatCommands.HEV_SUIT_TEMPLATE_ID)
			return;

		// Bind order must match Show, which pairs GridViews[i] with Containers.OfType<Grid>()[i];
		// Containers yields the Grids array in order.
		var grids = compoundItem.Grids;
		if (grids == null)
			return;

		int count = Mathf.Min(grids.Length, gridViews.Length);
		float x = 0f;
		float y = 0f;
		float rowHeight = 0f;
		float maxRight = 0f;
		for (int i = 0; i < count; i++)
		{
			Grid grid = grids[i];
			RectTransform rect = gridViews[i]._rectTransform;
			if (grid == null || rect == null)
				continue;

			float width = grid.GridWidth * CellPixels + 1f;
			float height = grid.GridHeight * CellPixels + 1f;
			if (x > 0f && x + width > MaxRowWidth)
			{
				x = 0f;
				y += rowHeight + PouchGap;
				rowHeight = 0f;
			}

			rect.anchorMin = new Vector2(0f, 1f);
			rect.anchorMax = new Vector2(0f, 1f);
			rect.pivot = new Vector2(0f, 1f);
			rect.anchoredPosition = new Vector2(x, -y);

			maxRight = Mathf.Max(maxRight, x + width);
			x += width + PouchGap;
			rowHeight = Mathf.Max(rowHeight, height);
		}

		// The packed layout is taller and wider than the Strandhogg prefab's baked rect; the
		// surrounding equipment screen positions the pockets/backpack panels from the card's
		// overall size, so stretch the card rect to the packed bounding box. Normalize to a
		// point-anchored rect pinned at the current top-left corner first: stretch-anchored
		// roots read sizeDelta as a margin offset, so they would not resize correctly.
		RectTransform card = __instance != null ? __instance.transform as RectTransform : null;
		if (card != null && count > 0)
		{
			RectTransform parent = card.parent as RectTransform;
			if (parent != null)
			{
				Vector2 topLeft = parent.InverseTransformPoint(card.TransformPoint(new Vector3(card.rect.xMin, card.rect.yMax, 0f)));
				card.anchorMin = new Vector2(0f, 1f);
				card.anchorMax = new Vector2(0f, 1f);
				card.pivot = new Vector2(0f, 1f);
				card.anchoredPosition = topLeft;
			}
			card.sizeDelta = new Vector2(maxRight, y + rowHeight);
		}

		// The containers list stacks the pockets/backpack/secured rows beneath the rig row by the
		// rig slot view's rect height (VL, spacing 45), and a settle pass after Show resizes both
		// the row and the card back to the vanilla card size. Grow the row to the packed height,
		// stop its HorizontalLayoutGroup from child-controlling the packed card, and re-assert for
		// a few seconds until the settle pass is over. Only when the card lives in a rig slot view
		// row — other ContainedGridsView surfaces (GridWindow, transfer screens) parent it to
		// something else.
		RectTransform row = card != null ? card.parent as RectTransform : null;
		if (row != null && row.GetComponent<SlotView>() != null)
		{
			ApplyRigRowHeight(card, row, maxRight, y + rowHeight);
			__instance.StartCoroutine(ReassertRigRow(card, row, maxRight, y + rowHeight));
		}

		// GridWindow surface: the window chrome fits around the card through the root's VL+CSF,
		// which reads the card's LayoutElement.
		RectTransform windowRoot = FindGridWindowRoot(card);
		if (windowRoot != null)
		{
			// The window root's VL+CSF enforces the card size from the card's LayoutElement,
			// which the prefab bakes at the vanilla card size; update it and rebuild so the
			// chrome fits the packed card, and re-assert in case a settle pass rewrites it.
			ApplyPackedCard(card, maxRight, y + rowHeight);
			LayoutRebuilder.ForceRebuildLayoutImmediate(windowRoot);
			__instance.StartCoroutine(ReassertWindow(card, windowRoot, maxRight, y + rowHeight));
		}

		if (!_layoutLogged)
		{
			_layoutLogged = true;
			log.LogInfo($"Repositioned {count} rig-card grid views for the HEV suit into {maxRight}x{y + rowHeight}.");
		}
	}

	// Re-asserts the packed card LayoutElement on a window surface until any settle pass is
	// over; the root's VL+CSF then fits the chrome around it.
	private static IEnumerator ReassertWindow(RectTransform card, RectTransform windowRoot, float width, float height)
	{
		for (int i = 0; i < 6; i++)
		{
			yield return new WaitForSecondsRealtime(0.5f);
			if (card == null || windowRoot == null)
			{
				yield break;
			}

			ApplyPackedCard(card, width, height);
			LayoutRebuilder.ForceRebuildLayoutImmediate(windowRoot);
		}
	}

	// Writes the packed size into the card's LayoutElement: the window root's VL+CSF reads it
	// to enforce the card size and fit the chrome, so a sizeDelta-only change reverts on the
	// next layout rebuild.
	private static void ApplyPackedCard(RectTransform card, float width, float height)
	{
		LayoutElement layoutElement = card.GetComponent<LayoutElement>();
		if (layoutElement != null)
		{
			layoutElement.preferredWidth = width;
			layoutElement.preferredHeight = height;
			layoutElement.minWidth = width;
			layoutElement.minHeight = height;
		}
		if (card.anchorMin == card.anchorMax)
		{
			card.sizeDelta = new Vector2(width, height);
		}
	}

	// Walks up from the packed card to the GridWindow root, if the card lives in a window
	// surface rather than the equipment screen's slot view rows.
	private static RectTransform FindGridWindowRoot(RectTransform card)
	{
		Transform t = card != null ? card.parent : null;
		for (int i = 0; i < 8 && t != null; i++, t = t.parent)
		{
			if (t.GetComponent<GridWindow>() != null)
			{
				return t as RectTransform;
			}
		}
		return null;
	}

	// Grows the rig slot view row to the packed card height and re-stacks the container list.
	private static void ApplyRigRowHeight(RectTransform card, RectTransform row, float width, float height)
	{
		HorizontalLayoutGroup layout = row.GetComponent<HorizontalLayoutGroup>();
		if (layout != null)
		{
			// Child control lets layout rebuilds resize/reposition the packed card back to the
			// prefab's baked geometry; the card keeps its own positions instead.
			layout.childControlWidth = false;
			layout.childControlHeight = false;
			layout.childScaleWidth = false;
			layout.childScaleHeight = false;
		}

		row.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
		if (card.anchorMin == card.anchorMax)
		{
			card.sizeDelta = new Vector2(width, height);
		}

		RectTransform content = row.parent as RectTransform;
		if (content != null)
		{
			// Re-runs the Content VL+CSF so the rows below stack under the grown rig row.
			LayoutRebuilder.ForceRebuildLayoutImmediate(content);
		}
	}

	// The vanilla settle pass runs asynchronously after Show and shrinks the row back, so
	// re-assert the heights until it is over; all steps are idempotent.
	private static IEnumerator ReassertRigRow(RectTransform card, RectTransform row, float width, float height)
	{
		for (int i = 0; i < 6; i++)
		{
			yield return new WaitForSecondsRealtime(0.5f);
			if (card == null || row == null)
			{
				yield break;
			}
			ApplyRigRowHeight(card, row, width, height);
		}
	}
}
