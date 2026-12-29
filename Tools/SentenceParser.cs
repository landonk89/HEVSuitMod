using BepInEx.Logging;
using HEVSuitMod.Types;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine;

namespace HEVSuitMod.Tools;

/// <summary>
/// Parses sentences.txt predefined sentences for VoiceController.
/// </summary>
public class SentenceParser
{
	private const string SENTENCES_FILE = "Assets/scripts/sentences.txt";
	private const string DEFAULT_DIRECTORY = "Assets/Sounds/";

	private readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource(typeof(SentenceParser).FullName);
	private readonly List<string> allFiles = [];
	private readonly List<string> missingFiles = []; // Catch 404s
	public readonly List<HEVSentence> allSentences = [];
	private string workingDirectory = DEFAULT_DIRECTORY;

	private readonly AssetBundle assets;
	private readonly float globalVolume;

	// The bundle and volume are passed in rather than read from HEVSuitMod.Instance: the parser is
	// built in Awake() before the singleton is published, so Instance would still be null.
	public SentenceParser(AssetBundle assets, float globalVolume)
	{
		this.assets = assets;
		this.globalVolume = globalVolume;
		allFiles = [..assets.GetAllAssetNames()];
		ParseAllSentences();
	}

	public void ParseAllSentences()
	{
		TextAsset hevSentencesFile = assets.LoadAsset<TextAsset>(SENTENCES_FILE);
		if (hevSentencesFile == null)
		{
			log.LogError("Failed to load sentences!!");
			return;
		}

		string[] hevSentences = hevSentencesFile.text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
		int sentenceCount = 0;
		foreach (string hevSentence in hevSentences)
		{
			if (hevSentence[0] == '/') // Skip comments
				continue;

			if (hevSentence[0] == '$') // Change working workingDirectory
			{
				workingDirectory = hevSentence.Substring(1);
				log.LogDebug($"Working workingDirectory changed to {workingDirectory}");
				continue;
			}
			sentenceCount++;
			allSentences.Add(ParseSentence(hevSentence));
		}

		// Reset to the base workingDirectory for future use
		workingDirectory = DEFAULT_DIRECTORY;
		log.LogInfo($"Parsed {sentenceCount} sentences.");
		if (missingFiles.Count > 0)
			log.LogWarning($"Encountered {missingFiles.Count} missing files:\n{BundleUtils.FileTree(missingFiles)}");
	}

	// --------------------------------------------------------------
	// HEVSentence:
	// The first word is the event name or itemId like 'Death' or '5926bb2186f7744b1c6c6e60'
	// Then each sound filename is placed in line with tags before it enclosed in square brackets [ ], each tag inside is separated by commas ','.
	// Tags: l=loops (int), i=interval between loops (float), p=pitch (float), v=volume multiplier (float), d=delay before the clip (float).
	// Multiple tags per file are supported, so something like '[d:0.5,l:2,p:1.2,v:0.8]filename' will work
	// Example sentence: Death [l:2]fx/beep [d:0.1,l:2]fx/beep [d:0.1]fx/beep [d:0.1]fx/beep [d:0.1,p:1.2,v:0.5]fx/flatline
	// --------------------------------------------------------------
	public HEVSentence ParseSentence(string sentence)
	{
		ReadOnlySpan<char> span = sentence.AsSpan();
		List<HEVAudioClip> clips = [];

		int index = span.IndexOf(' ');
		if (index < 0)
		{
			log.LogWarning($"Malformed sentence, no identifier: '{sentence}'");
			return new HEVSentence(string.Empty, clips);
		}

		int position = index + 1;
		var firstToken = span[..index];
		while (position <= span.Length)
		{
			int next = span[position..].IndexOf(' ');
			ReadOnlySpan<char> token;
			if (next == -1)
			{
				token = span[position..];
				position = span.Length + 1;
			}
			else
			{
				token = span.Slice(position, next);
				position += next + 1;
			}

			if (token.IsEmpty)
				continue;

			int loops = 1;
			float interval = 0f; // Default space between loops
			float pitch = 1f;
			float volume = globalVolume;
			float delay = HEVSuitMod.DEFAULT_PLAYBACK_DELAY;

			var file = token;
			if (!token.IsEmpty && token[0] == '[')
			{
				int end = token.IndexOf(']');
				if (end < 0)
				{
					log.LogWarning($"Unclosed '[' in '{token.ToString()}'; skipping token.");
					continue;
				}

				var parameters = token[1..end];
				while (!parameters.IsEmpty)
				{
					int comma = parameters.IndexOf(',');
					ReadOnlySpan<char> pair;
					if (comma == -1)
					{
						pair = parameters;
						parameters = [];
					}
					else
					{
						pair = parameters[..comma];
						parameters = parameters[(comma + 1)..];
					}

					int colon = pair.IndexOf(':');
					if (colon < 0)
					{
						log.LogWarning($"Tag '{pair.ToString()}' is missing a ':' separator; ignoring it.");
						continue;
					}

					var key = pair[..colon];
					var val = pair[(colon + 1)..];

					// Parse with the invariant culture: a comma decimal separator on a
					// non-English locale would otherwise make float.Parse throw and abort
					// the whole bundle load.
					if (key.SequenceEqual("l"))
					{
						if (int.TryParse(val.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLoops))
							loops = parsedLoops;
						else
							log.LogWarning($"Invalid loop count '{val.ToString()}' in tag '{pair.ToString()}'; using 1.");
					}
					else if (key.SequenceEqual("i"))
					{
						if (float.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedInterval))
							interval = parsedInterval;
						else
							log.LogWarning($"Invalid interval '{val.ToString()}' in tag '{pair.ToString()}'; using 0.");
					}
					else if (key.SequenceEqual("p"))
					{
						if (float.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedPitch))
							pitch = parsedPitch;
						else
							log.LogWarning($"Invalid pitch '{val.ToString()}' in tag '{pair.ToString()}'; using 1.");
					}
					else if (key.SequenceEqual("v"))
					{
						if (float.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedVolume))
							volume *= parsedVolume;
						else
							log.LogWarning($"Invalid volume '{val.ToString()}' in tag '{pair.ToString()}'; using 1.");
					}
					else if (key.SequenceEqual("d"))
					{
						if (float.TryParse(val.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedDelay))
							delay = parsedDelay;
						else
							log.LogWarning($"Invalid delay '{val.ToString()}' in tag '{pair.ToString()}'; using the default.");
					}
					else
						log.LogWarning($"Unknown tag '{pair.ToString()}' on '{token.ToString()}'; ignoring it.");
				}
				file = token[(end + 1)..];
			}

			string path = workingDirectory + file.ToString() + ".wav";
			// The bundle's asset names and the sentence file's casing can disagree, so match
			// case-insensitively and load using the bundle's real name.
			int assetIndex = allFiles.FindIndex(f => f.Equals(path, StringComparison.OrdinalIgnoreCase));
			if (assetIndex < 0)
			{
				string missingFile = $"hevsuit.bundle/{path}";
				if (!missingFiles.Contains(missingFile))
					missingFiles.Add(missingFile);

				continue;
			}

			// IL2CPP.UnboxValue (behind BundleUtils.LoadAsset<T>) returns null only when the
			// asset is missing — which FindIndex just ruled out — and throws
			// InvalidCastException when the name exists but isn't an AudioClip. Fold the
			// throw into the null path so one bad asset can't abort the whole bundle load.
			AudioClip clipAsset;
			try
			{
				clipAsset = assets.LoadAsset<AudioClip>(allFiles[assetIndex]);
			}
			catch (InvalidCastException)
			{
				clipAsset = null;
			}
			if (clipAsset == null)
			{
				log.LogWarning($"Asset '{allFiles[assetIndex]}' is not an AudioClip; skipping.");
				continue;
			}

			clips.Add(new HEVAudioClip(clipAsset, loops, interval, pitch, volume, delay));
		}
		return new HEVSentence(firstToken.ToString(), clips);
	}
}
