#if DEBUG
using System;
using UnityEngine;

namespace HEVSuitMod.Components;

// Test harness, Debug builds only. BasePlugin (BepInEx 6) is not a Unity object and has
// no Update(), so the old BaseUnityPlugin.Update() debug keys live here instead.
public class DebugInputController : MonoBehaviour
{
	public DebugInputController(IntPtr ptr) : base(ptr)
	{
	}

	private void Update()
	{
		if (Input.GetKeyDown(KeyCode.F1))
			HEVSuitMod.Instance.MedicalController?.UseInjector("etgchange");

		if (Input.GetKeyDown(KeyCode.F2))
			HEVSuitMod.Instance.MedicalController?.UseInjector("morphine");

		if (Input.GetKeyDown(KeyCode.F3))
			HEVSuitMod.Instance.MedicalController?.UseInjector("zagustin");

		if (Input.GetKeyDown(KeyCode.F4))
		{
			HEVSuitMod.Instance.VoiceController?.PlaySentenceById("MajorFracture");
			HEVSuitMod.Instance.VoiceController?.PlaySentenceById("GiveMorphine");
		}

		if (Input.GetKeyDown(KeyCode.F5))
		{
			HEVSuitMod.Instance.VoiceController?.PlaySentenceById("HeavyBleeding");
			HEVSuitMod.Instance.VoiceController?.PlaySentenceById("GiveTourniquet");
		}
	}
}
#endif