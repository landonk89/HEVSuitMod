using System.Collections.Generic;
using UnityEngine;

namespace HEVSuitMod.Tools;

/// <summary>
/// EFT's own <c>EnumerableExtensions.PickRandom</c> takes Il2CppSystem collections in SPT 5.0,
/// so a plain managed <c>List&lt;T&gt;</c> no longer binds to it. Same behaviour as the game's
/// <c>IReadOnlyList&lt;T&gt;</c> overload, for the managed lists this mod actually holds.
/// </summary>
public static class CollectionExtensions
{
	public static T PickRandom<T>(this IList<T> source)
	{
		if (source == null || source.Count == 0)
			return default;

		return source[Random.Range(0, source.Count)];
	}
}
