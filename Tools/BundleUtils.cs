using Il2CppInterop.Runtime;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace HEVSuitMod.Tools;

public static class BundleUtils
{
	//private static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(BundleUtils).FullName);

	/// <summary>
	/// IL2CPP's AssetBundle.LoadAsset has no generic overload — it always hands back a
	/// UnityEngine.Object. UnboxValue re-wraps the pointer as T after verifying the real
	/// IL2CPP class, which is exactly what Unity's own <c>LoadAssetWithSubAssets&lt;T&gt;</c> does
	/// internally, so a plain (T) cast is not enough.
	///
	/// The name-only overload is not enough either: a texture imported as a Sprite is
	/// bundled twice under its asset path (the Texture2D entry first, the Sprite second),
	/// and the non-generic lookup resolves the duplicate to the Texture2D. Passing the
	/// expected type makes the native side pick the matching entry — the same thing
	/// Unity's generic <c>LoadAsset&lt;T&gt;</c> did on Mono.
	/// </summary>
	public static T LoadAsset<T>(this AssetBundle bundle, string name) where T : UnityEngine.Object
	{
		return IL2CPP.UnboxValue<T>(bundle.LoadAsset(name, typeof(T)));
	}

	// Simple tree node
	private class Node
	{
		public string Name { get; }
		public Dictionary<string, Node> Children { get; }

		public Node(string name)
		{
			Name = name;
			Children = new Dictionary<string, Node>(StringComparer.OrdinalIgnoreCase);
		}

		public bool IsFile => Children.Count == 0;
	}

	/// <summary>
	/// Generate a tree of files similar to Windows TREE /F
	/// </summary>
	public static string FileTree(List<string> files)
	{
		var tree = new Node("ROOT");
		foreach (var file in files)
		{
			var parts = file.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
			Node current = tree;

			foreach (var part in parts)
			{
				if (!current.Children.ContainsKey(part))
					current.Children[part] = new Node(part);

				current = current.Children[part];
			}
		}

		var sb = new StringBuilder();
		var children = tree.Children.Values.ToList();

		for (int i = 0; i < children.Count; i++)
			BuildTreeRecursive(sb, children[i], "", i == children.Count - 1);

		return sb.ToString();

		void BuildTreeRecursive(StringBuilder sb, Node node, string prefix, bool isLast)
		{
			sb.Append(prefix);
			if (!string.IsNullOrEmpty(prefix))
				sb.Append(isLast ? "└── " : "├── ");
			sb.AppendLine(node.Name);

			string childPrefix = prefix + (isLast ? "    " : "│   ");

			// Files first
			var orderedChildren = node.Children.Values
				.OrderByDescending(c => c.IsFile)
				.ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
				.ToList();

			for (int i = 0; i < orderedChildren.Count; i++)
				BuildTreeRecursive(sb, orderedChildren[i], childPrefix, i == orderedChildren.Count - 1);
		}
	}
}
