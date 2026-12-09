using BepInEx.Logging;
using Comfort.Common;
using Diz.Jobs;
using EFT;
using EFT.HealthSystem;
using EFT.InventoryLogic;
using EFT.UI;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace HEVSuitMod.Tools;

/// <summary>
/// Cheat helpers for the impulse console command. Everything here is best effort: when a weapon,
/// compatible ammo, or free space is missing, log what failed and give up.
/// </summary>
public static class CheatCommands
{
	private static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(CheatCommands).FullName);

	// Stack size for the loose ammo given to singly loaded weapons.
	private const int LOOSE_AMMO_STACK_SIZE = 30;

	// The same body parts FullHealthRegenerationEffect restores — everything except Common.
	private static readonly EBodyPart[] RestoredBodyParts =
	[
		EBodyPart.Chest,
		EBodyPart.LeftArm,
		EBodyPart.LeftLeg,
		EBodyPart.RightArm,
		EBodyPart.RightLeg,
		EBodyPart.Stomach,
		EBodyPart.Head,
	];

	/// <summary>
	/// Fully restores the local player's body part health, stops the bleeding, and heals fractures on those parts.
	/// </summary>
	public static void RestoreHealth()
	{
		Player player = GamePlayerOwner.MyPlayer;
		if (player == null)
		{
			log.LogError("RestoreHealth() - no local player.");
			return;
		}

		foreach (EBodyPart bodyPart in RestoredBodyParts)
		{
			player.ActiveHealthController.FullRestoreBodyPart(bodyPart);
			// FullRestoreBodyPart only resets health and bleeding; fractures are a separate effect.
			player.ActiveHealthController.RemoveEffect<ActiveHealthController.Fracture>(bodyPart);
		}

		ConsoleScreen.Log("Health restored.");
	}

	/// <summary>
	/// Gives the local player ammo for the weapon they are holding. Weapons with detachable
	/// magazines get a compatible magazine filled to capacity — an existing one from the
	/// inventory when possible, otherwise a newly built one — and reloaded through the
	/// weapon's own reload operation (plus one round chambered when possible); everything
	/// else gets a stack of loose ammo placed in the inventory.
	/// </summary>
	public static async Task GiveAmmo()
	{
		Player player = GamePlayerOwner.MyPlayer;
		if (player == null)
		{
			log.LogError("GiveAmmo() - no local player.");
			return;
		}

		if (player.HandsController?.Item is not Weapon weapon)
		{
			ConsoleScreen.Log("GiveAmmo() - no weapon in hands.");
			return;
		}

		ItemFactory itemFactory = Singleton<ItemFactory>.Instance;
		List<Item> createdItems = [];

		// Ammo this weapon can fire: chamber filters when it has chambers, otherwise the attached
		// (or newly created) magazine's cartridge filter.
		List<MongoID> ammoTemplateIds = weapon.HasChambers
			? ConcreteAmmoTemplateIds(weapon.Chambers.SelectMany(chamber => chamber.Filters))
			: [];

		if (weapon.GetMagazineSlot() is Slot magazineSlot)
		{
			Magazine magazine = weapon.GetCurrentMagazine();
			if (magazine == null)
			{
				// Prefer a compatible magazine already in the inventory; only build one when none fits.
				magazine = FindExistingReloadMagazine(player, magazineSlot);
				if (magazine != null)
				{
					if (await ReuseInventoryMagazine(player, weapon, magazine, ammoTemplateIds, createdItems))
						return;
					// The reusable magazine is empty and nothing fits it — fall through to loose rounds.
				}
				else
				{
					// No magazine inserted: build a filled one, preload its asset bundles while it is
					// still invisible, then hand it to the weapon's own reload pipeline so the game
					// spawns its 3D model and keeps search/inventory state sane. Bundles load before
					// placement because an icon rendered before its bundle loads stays blank all raid.
					Magazine newMagazine = PrepareReloadMagazine(itemFactory, player, magazineSlot, ammoTemplateIds, createdItems, out MongoID loadedAmmoTemplateId);
					if (newMagazine != null)
					{
						await LoadBundles(createdItems);
						if (!CommitReloadMagazine(player, weapon, newMagazine, loadedAmmoTemplateId, createdItems))
						{
							// No room to park it anywhere — last resort: add it straight to the weapon.
							if (!magazineSlot.AddWithoutRestrictions(newMagazine).Succeeded)
							{
								log.LogError("GiveAmmo() - couldn't place or add the new magazine.");
								return;
							}
							ConsoleScreen.Log("No room to park the new magazine; added it straight to the weapon.");
							return;
						}
						StartWeaponReload(player, newMagazine);
						ConsoleScreen.Log("Loaded a new magazine and reloaded the weapon.");
						return;
					}

					// Reload pipeline unavailable (weapon busy, no compatible magazine) — old direct slot add.
					magazine = CreateMagazine(itemFactory, player, magazineSlot, createdItems);
				}
			}
			if (magazine != null)
			{
				if (ammoTemplateIds.Count == 0)
					ammoTemplateIds = ConcreteAmmoTemplateIds(magazine.Cartridges.Filters);

				int freeCapacity = magazine.MaxCount - magazine.Count;
				if (freeCapacity > 0)
				{
					foreach (MongoID ammoTemplateId in ammoTemplateIds.OrderBy(_ => Guid.NewGuid()))
					{
						if (LoadMagazine(itemFactory, player, magazine, ammoTemplateId, freeCapacity, createdItems))
						{
							ChamberOneRound(weapon, ammoTemplateId, createdItems);
							ConsoleScreen.Log($"Loaded {freeCapacity} rounds into the magazine.");
							await LoadBundles(createdItems);
							return;
						}
					}
				}

				// Magazine full or nothing fits it — fall through to loose rounds below.
			}
		}

		if (ammoTemplateIds.Count == 0)
		{
			ConsoleScreen.Log("GiveAmmo() - no compatible ammo for this weapon.");
			return;
		}

		MongoID looseAmmoTemplateId = ammoTemplateIds.PickRandom();
		if (PlaceLooseAmmo(itemFactory, player, looseAmmoTemplateId, createdItems))
		{
			ConsoleScreen.Log($"Added {LOOSE_AMMO_STACK_SIZE} loose rounds to the inventory.");
			await LoadBundles(createdItems);
		}
		else
			ConsoleScreen.Log("GiveAmmo() - no room in the inventory for loose ammo.");
	}

	private static List<MongoID> ConcreteAmmoTemplateIds(IEnumerable<ItemFilter> filters)
	{
		ItemFactory itemFactory = Singleton<ItemFactory>.Instance;
		return filters
			.SelectMany(filter => filter.Filter)
			.Where(templateId => itemFactory.ItemTemplates.TryGetValue(templateId, out ItemTemplate template) && template._type == NodeType.Item)
			.Distinct()
			.ToList();
	}

	private static Magazine CreateMagazine(ItemFactory itemFactory, Player player, Slot magazineSlot, List<Item> createdItems)
	{
		List<MongoID> magazineTemplateIds = ConcreteAmmoTemplateIds(magazineSlot.Filters);
		if (magazineTemplateIds.Count == 0)
			return null;

		MongoID magazineTemplateId = magazineTemplateIds.PickRandom();
		Item item = itemFactory.GetPresetItem(magazineTemplateId.ToString());
		Learn(player, magazineTemplateId);
		if (!magazineSlot.AddWithoutRestrictions(item).Succeeded)
		{
			log.LogError($"CreateMagazine() - couldn't add {magazineTemplateId} to the magazine slot.");
			return null;
		}

		createdItems.Add(item);
		return item as Magazine;
	}

	/// <summary>
	/// Builds a filled magazine without placing it anywhere yet, so the caller can preload its
	/// asset bundles before the item becomes visible to the UI — an icon rendered before its
	/// bundle loads stays blank for the whole raid. Loads one compatible ammo type to capacity
	/// and reports it back for chambering. Returns null when the weapon is busy or nothing fits;
	/// the caller then falls back.
	/// </summary>
	private static Magazine PrepareReloadMagazine(ItemFactory itemFactory, Player player, Slot magazineSlot, List<MongoID> chamberAmmoTemplateIds, List<Item> createdItems, out MongoID loadedAmmoTemplateId)
	{
		loadedAmmoTemplateId = default;
		IFirearmHandsController hands = player.HandsController as IFirearmHandsController;
		if (hands == null || !hands.CanStartReload())
			return null;

		List<MongoID> magazineTemplateIds = ConcreteAmmoTemplateIds(magazineSlot.Filters);
		if (magazineTemplateIds.Count == 0)
			return null;

		MongoID magazineTemplateId = magazineTemplateIds.PickRandom();
		Magazine magazine = itemFactory.GetPresetItem(magazineTemplateId.ToString()) as Magazine;
		if (magazine == null)
			return null;
		Learn(player, magazineTemplateId);

		List<MongoID> ammoTemplateIds = chamberAmmoTemplateIds.Count > 0
			? chamberAmmoTemplateIds
			: ConcreteAmmoTemplateIds(magazine.Cartridges.Filters);
		foreach (MongoID ammoTemplateId in ammoTemplateIds.OrderBy(_ => Guid.NewGuid()))
		{
			if (LoadMagazine(itemFactory, player, magazine, ammoTemplateId, magazine.MaxCount, createdItems))
			{
				loadedAmmoTemplateId = ammoTemplateId;
				createdItems.Add(magazine);
				return magazine;
			}
		}
		return null;
	}

	/// <summary>
	/// Chambers one round of the same template the magazine was loaded with — the reload only tops
	/// an empty chamber from the new magazine, so a pre-chambered round keeps the total at mag + 1 —
	/// then parks the magazine where loot naturally goes (vest, pockets, backpack, sorting table)
	/// marked known to search: without this the SearchableGrid renders it as a hatched mystery cell
	/// and the reload's ItemManipulator.Move can reject it. Must run after the item's bundles are
	/// loaded so its icon renders on first view. Returns false when there is no room to park it.
	/// </summary>
	private static bool CommitReloadMagazine(Player player, Weapon weapon, Magazine magazine, MongoID loadedAmmoTemplateId, List<Item> createdItems)
	{
		ChamberOneRound(weapon, loadedAmmoTemplateId, createdItems);

		GridItemAddress location = null;
		foreach (Grid grid in player.Inventory.Equipment.GetPrioritizedGridsForUnloadedObject(backpackIncluded: true))
		{
			location = grid.FindLocationForItem(magazine);
			if (location != null)
				break;
		}
		if (location == null || !location.Grid.Add(magazine, location.LocationInGrid, simulate: false).Succeeded)
		{
			if (!player.Inventory.SortingTable.Grid.AddAnywhere(magazine, EErrorHandlingType.Log).Succeeded)
				return false;
		}
		MarkAsKnown(player, magazine);
		return true;
	}

	/// <summary>
	/// Hands a prepared magazine to the weapon's own reload operation: it moves the magazine into
	/// the weapon, plays the reload animation, and spawns its 3D model. A direct slot add does
	/// none of that and leaves an invisible "ghost" magazine the inventory can't interact with.
	/// </summary>
	private static void StartWeaponReload(Player player, Magazine magazine)
	{
		IFirearmHandsController hands = player.HandsController as IFirearmHandsController;
		if (hands == null || !hands.CanStartReload())
		{
			log.LogWarning("GiveAmmo() - weapon is busy; the new magazine stays in the inventory.");
			return;
		}

		hands.ReloadMag(magazine, null, (IResult result) =>
		{
			if (result != null && result.Failed)
				log.LogWarning($"GiveAmmo() - magazine reload failed: {result}");
		});
	}

	private static bool LoadMagazine(ItemFactory itemFactory, Player player, Magazine magazine, MongoID ammoTemplateId, int count, List<Item> createdItems)
	{
		Item ammo = itemFactory.GetPresetItem(ammoTemplateId.ToString());
		if (!magazine.Cartridges.CheckCompatibility(ammo))
			return false;

		Learn(player, ammoTemplateId);
		ammo.StackObjectsCount = count;
		if (!magazine.Cartridges.Add(ammo, simulate: false).Succeeded)
			return false;

		createdItems.Add(ammo);
		return true;
	}

	private static void ChamberOneRound(Weapon weapon, MongoID ammoTemplateId, List<Item> createdItems)
	{
		if (!weapon.HasChambers)
			return;

		Item ammo = Singleton<ItemFactory>.Instance.GetPresetItem(ammoTemplateId.ToString());
		ammo.StackObjectsCount = 1;
		foreach (Slot chamber in weapon.Chambers)
		{
			if (chamber.ContainedItem == null && chamber.Add(ammo, simulate: false).Succeeded)
			{
				createdItems.Add(ammo);
				return;
			}
		}
	}

	private static bool PlaceLooseAmmo(ItemFactory itemFactory, Player player, MongoID ammoTemplateId, List<Item> createdItems)
	{
		Item looseAmmo = itemFactory.GetPresetItem(ammoTemplateId.ToString());
		Learn(player, ammoTemplateId);
		looseAmmo.StackObjectsCount = LOOSE_AMMO_STACK_SIZE;

		// Prefer the spots loot naturally goes: vest, then pockets, then backpack.
		foreach (Grid grid in player.Inventory.Equipment.GetPrioritizedGridsForUnloadedObject(backpackIncluded: true))
		{
			GridItemAddress location = grid.FindLocationForItem(looseAmmo);
			if (location != null && grid.Add(looseAmmo, location.LocationInGrid, simulate: false).Succeeded)
			{
				createdItems.Add(looseAmmo);
				MarkAsKnown(player, looseAmmo);
				return true;
			}
		}

		// Last resort: the inventory grid itself.
		if (!player.Inventory.SortingTable.Grid.AddAnywhere(looseAmmo, EErrorHandlingType.Log).Succeeded)
			return false;

		createdItems.Add(looseAmmo);
		MarkAsKnown(player, looseAmmo);
		return true;
	}

	/// <summary>
	/// Loads the asset bundles of every item this cheat created. Mid-raid items are not part of
	/// the raid's preload set, so without this the game throws "…bundle is not loaded" when it
	/// spawns their visual objects (chambered rounds, magazines). Same call Corpse and airdrop
	/// loot use for items that appear mid-raid; the tokens are kept alive by ObjectsFactory until
	/// the raid ends.
	/// </summary>
	private static async Task LoadBundles(List<Item> createdItems)
	{
		if (createdItems.Count == 0)
			return;

		List<ResourceKey> prefabPaths = createdItems
			.SelectMany(item => item.GetPrefabPathsWithChildren())
			.Where(path => !string.IsNullOrEmpty(path))
			.Distinct()
			.Select(path => new ResourceKey { path = path })
			.ToList();

		try
		{
			await Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(
				ObjectsFactory.PoolsCategory.Raid,
				ObjectsFactory.AssemblyType.Local,
				prefabPaths,
				JobYieldPriority.Low);
		}
		catch (Exception exception)
		{
			log.LogError($"LoadBundles() - bundle preload failed: {exception.Message}");
		}
	}

	private static void Learn(Player player, MongoID templateId)
	{
		Profile profile = player.Profile;
		if (profile?.Encyclopedia != null && !profile.Encyclopedia.ContainsKey(templateId))
		{
			profile.LearnInEncyclopedia(templateId);
		}
	}

	/// <summary>
	/// Finds a magazine that fits the weapon's magazine slot in the inventory (vest, pockets, then
	/// backpack grids), preferring an empty one. Returns null when nothing fits — the caller builds
	/// a new magazine instead.
	/// </summary>
	private static Magazine FindExistingReloadMagazine(Player player, Slot magazineSlot)
	{
		Magazine fallback = null;
		foreach (Grid grid in player.Inventory.Equipment.GetPrioritizedGridsForUnloadedObject(backpackIncluded: true))
		{
			foreach (Item item in grid.Items)
			{
				if (item is not Magazine magazine || !magazineSlot.Filters.Any(filter => filter.CheckItemFilter(item)))
					continue;
				if (magazine.Count == 0)
					return magazine;
				fallback ??= magazine;
			}
		}
		return fallback;
	}

	/// <summary>
	/// Tops up a compatible magazine found in the inventory (an empty one is preferred by the
	/// caller), preloads its asset bundles, chambers one round, and hands it to the weapon's
	/// reload operation. Returns false when the magazine ends up empty — the caller then gives
	/// loose rounds instead.
	/// </summary>
	private static async Task<bool> ReuseInventoryMagazine(Player player, Weapon weapon, Magazine magazine, List<MongoID> ammoTemplateIds, List<Item> createdItems)
	{
		MarkAsKnown(player, magazine);
		// Preload the reused magazine's bundles too: it may never have been rendered before, and
		// the reload moves it into the weapon where its icon and 3D model are spawned.
		createdItems.Add(magazine);
		ConsoleScreen.Log($"Reusing an existing magazine from the inventory: {magazine.ShortName}.");

		if (ammoTemplateIds.Count == 0)
			ammoTemplateIds = ConcreteAmmoTemplateIds(magazine.Cartridges.Filters);

		int freeCapacity = magazine.MaxCount - magazine.Count;
		bool toppedUp = false;
		MongoID loadedAmmoTemplateId = default;
		if (freeCapacity > 0)
		{
			ItemFactory itemFactory = Singleton<ItemFactory>.Instance;
			foreach (MongoID ammoTemplateId in ammoTemplateIds.OrderBy(_ => Guid.NewGuid()))
			{
				if (LoadMagazine(itemFactory, player, magazine, ammoTemplateId, freeCapacity, createdItems))
				{
					loadedAmmoTemplateId = ammoTemplateId;
					toppedUp = true;
					break;
				}
			}
		}

		await LoadBundles(createdItems);
		if (toppedUp)
		{
			ChamberOneRound(weapon, loadedAmmoTemplateId, createdItems);
			ConsoleScreen.Log($"Loaded {freeCapacity} rounds into the magazine.");
		}

		if (magazine.Count == 0)
		{
			ConsoleScreen.Log("GiveAmmo() - the reusable magazine is empty and no ammo fits it.");
			return false;
		}

		StartWeaponReload(player, magazine);
		return true;
	}

	/// <summary>
	/// Tops up every equipped weapon's magazine — primary, secondary, and holster — plus any spare
	/// magazines in the inventory that fit those weapons: one compatible ammo type per magazine to
	/// full capacity, and one round chambered per weapon that received rounds. Already-full
	/// magazines are skipped, so the one GiveAmmo just reloaded is left alone.
	/// </summary>
	public static async Task FillInventoryMagazines()
	{
		Player player = GamePlayerOwner.MyPlayer;
		if (player == null)
		{
			log.LogError("FillInventoryMagazines() - no local player.");
			return;
		}

		List<Weapon> weapons = [];
		foreach (EquipmentSlot slot in new[] { EquipmentSlot.FirstPrimaryWeapon, EquipmentSlot.SecondPrimaryWeapon, EquipmentSlot.Holster })
		{
			if (ItemUtils.TryGetEquipment<Weapon>(slot, out Weapon weapon))
				weapons.Add(weapon);
		}
		if (player.HandsController?.Item is Weapon heldWeapon && !weapons.Contains(heldWeapon))
			weapons.Add(heldWeapon);

		if (weapons.Count == 0)
		{
			ConsoleScreen.Log("FillInventoryMagazines() - no equipped weapons.");
			return;
		}

		ItemFactory itemFactory = Singleton<ItemFactory>.Instance;
		List<Item> createdItems = [];
		int filledCount = 0;
		foreach (Weapon weapon in weapons)
		{
			if (weapon.GetMagazineSlot() is not Slot magazineSlot)
				continue;

			MongoID chamberAmmoTemplateId = default;

			Magazine currentMagazine = weapon.GetCurrentMagazine();
			if (currentMagazine != null)
			{
				int freeCapacity = currentMagazine.MaxCount - currentMagazine.Count;
				if (freeCapacity > 0)
				{
					MarkAsKnown(player, currentMagazine);
					MongoID loadedAmmoTemplateId = FillMagazine(itemFactory, player, currentMagazine, freeCapacity, createdItems);
					if (loadedAmmoTemplateId != default)
					{
						filledCount++;
						chamberAmmoTemplateId = loadedAmmoTemplateId;
					}
				}
			}

			foreach (Grid grid in player.Inventory.Equipment.GetPrioritizedGridsForUnloadedObject(backpackIncluded: true))
			{
				foreach (Item item in grid.Items.ToList())
				{
					if (item is not Magazine magazine || !magazineSlot.Filters.Any(filter => filter.CheckItemFilter(item)))
						continue;

					int freeCapacity = magazine.MaxCount - magazine.Count;
					if (freeCapacity <= 0)
						continue;

					MarkAsKnown(player, magazine);
					MongoID loadedAmmoTemplateId = FillMagazine(itemFactory, player, magazine, freeCapacity, createdItems);
					if (loadedAmmoTemplateId == default)
						continue;

					filledCount++;
					if (chamberAmmoTemplateId == default)
						chamberAmmoTemplateId = loadedAmmoTemplateId;
				}
			}

			if (chamberAmmoTemplateId != default)
				ChamberOneRound(weapon, chamberAmmoTemplateId, createdItems);
		}

		await LoadBundles(createdItems);
		ConsoleScreen.Log(filledCount > 0
			? $"Filled {filledCount} magazine(s) to full."
			: "No compatible magazines to fill.");
	}

	private static MongoID FillMagazine(ItemFactory itemFactory, Player player, Magazine magazine, int freeCapacity, List<Item> createdItems)
	{
		foreach (MongoID ammoTemplateId in ConcreteAmmoTemplateIds(magazine.Cartridges.Filters).OrderBy(_ => Guid.NewGuid()))
		{
			if (LoadMagazine(itemFactory, player, magazine, ammoTemplateId, freeCapacity, createdItems))
				return ammoTemplateId;
		}
		log.LogWarning($"FillInventoryMagazines() - no compatible ammo fits {magazine.TemplateId}.");
		return default;
	}

	/// <summary>
	/// Marks an item known to search, exactly like a mid-raid pickup would. Items parked in a
	/// SearchableGrid without this stay unknown and render as a hatched mystery cell; the guard
	/// keeps ActiveSearchController from logging "Item is already found" for known items.
	/// </summary>
	private static void MarkAsKnown(Player player, Item item)
	{
		if (player.InventoryController?.SearchController is IPlayerSearchController search && !search.IsItemKnown(item))
			search.SetItemAsKnown(item, raiseEvents: true);
	}

	/// <summary>
	/// Dumps every grid of the local player's inventory (rig, pockets, backpack, sorting table)
	/// with each item's template, stack size, position, and whether search knows about it, plus
	/// the held weapon's magazine and chamber state. Diagnostic for the ghost-magazine cheat: a
	/// hatched mystery cell means an item parked in a SearchableGrid without being marked known.
	/// </summary>
	public static void DumpInventoryState()
	{
		Player player = GamePlayerOwner.MyPlayer;
		if (player == null)
		{
			log.LogError("DumpInventoryState() - no local player.");
			return;
		}

		ISearchController search = player.InventoryController?.SearchController;
		StringBuilder sb = new StringBuilder();
		sb.AppendLine("=== HEVSuitMod inventory dump ===");

		int gridNumber = 0;
		foreach (Grid grid in player.Inventory.Equipment.GetPrioritizedGridsForUnloadedObject(backpackIncluded: true))
			DumpGrid(sb, search, $"Grid #{gridNumber++}", grid);

		if (player.Inventory.SortingTable != null)
			DumpGrid(sb, search, "SortingTable", player.Inventory.SortingTable.Grid);

		if (player.HandsController?.Item is Weapon weapon)
		{
			sb.AppendLine($"Weapon: {weapon.TemplateId} \"{weapon.ShortName}\"");
			Magazine magazine = weapon.GetCurrentMagazine();
			sb.AppendLine(magazine == null
				? "  Magazine: none"
				: $"  Magazine: {magazine.TemplateId} x{magazine.Count}/{magazine.MaxCount} known={DescribeKnown(search, magazine)}");
			foreach (Slot chamber in weapon.Chambers)
			{
				Item chamberItem = chamber.ContainedItem;
				sb.AppendLine(chamberItem == null
					? "  Chamber: empty"
					: $"  Chamber: {chamberItem.TemplateId} x{chamberItem.StackObjectsCount}");
			}
		}

		log.LogMessage(sb.ToString());
		ConsoleScreen.Log("Inventory state dumped to the BepInEx log.");
	}

	private static void DumpGrid(StringBuilder sb, ISearchController search, string label, Grid grid)
	{
		sb.AppendLine($"{label}: {grid.GetType().Name} (searchable={grid is ISearchableContainer})");
		foreach (Item item in grid.Items)
		{
			string location = item.CurrentAddress is GridItemAddress gridAddress
				? $"({gridAddress.LocationInGrid.x},{gridAddress.LocationInGrid.y})"
				: "?";
			sb.AppendLine($"  {item.TemplateId} \"{item.ShortName}\" x{item.StackObjectsCount} at={location} known={DescribeKnown(search, item)}");
		}
	}

	private static string DescribeKnown(ISearchController search, Item item)
	{
		if (search == null || item.CurrentAddress == null)
			return "?";
		return search.IsItemKnown(item).ToString();
	}
}