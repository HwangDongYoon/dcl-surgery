using System;
using DigitalCadeva.Haptics;
using UnityEngine;

namespace DCL.Surgery
{
    // Publishes CT splenectomy instrument contacts to the shared haptics hub (docs/HAPTIC_OUTPUT_MODULE.md).
    // No device is connected: the default hub is a safe no-op. Touch, Grasp (forceps), Tension (blocked organ hold), Cut (incision segment), Release.
    // Normal and penetration follow what the hand pose already uses (surface up, no depth): untuned, clinicalValidation=false.
    public static class SurgeryHaptics
    {
        static HapticEventHub hub;
        static bool failed, touching;
        static string touchTissue, touchTool;
        static Vector3 touchPoint;
        public static int Published { get; private set; }
        static readonly int[] kindCounts = new int[5];

        public static HapticEventHub Hub
        {
            get
            {
                if (hub != null || failed) return hub;
                try { hub = HapticRig.CreateDefault(HapticProfile.LoadDefault()); hub.Published += e => { Published++; kindCounts[(int)e.Kind]++; }; }
                catch (Exception error) { failed = true; Debug.LogWarning("DCL_HAPTICS disabled: " + error.Message); }
                return hub;
            }
        }

        // Call every instrument move. Pressed contact publishes Touch each frame (Tension while the hold is blocked);
        // the first pressed forceps frame also publishes Grasp; the first unpressed move after it publishes Release.
        public static void Contact(bool pressed, string tissue, string tool, Vector3 point, bool tension = false)
        {
            if (pressed && !string.IsNullOrEmpty(tissue) && !string.IsNullOrEmpty(tool))
            {
                if (!touching && tool == "forceps") Publish(HapticEventKind.Grasp, tissue, tool, point);
                touching = Publish(tension ? HapticEventKind.Tension : HapticEventKind.Touch, tissue, tool, point);
                if (touching) { touchTissue = tissue; touchTool = tool; touchPoint = point; }
            }
            else Release();
        }

        public static void Release()
        {
            if (!touching) return;
            touching = false;
            Publish(HapticEventKind.Release, touchTissue, touchTool, touchPoint);
        }

        // Tool change, stage change, home or completion: silence every adapter.
        public static void StopAll()
        {
            Release();
            Hub?.StopAll();
        }

        // One accepted incision segment.
        public static void Cut(string tissue, string tool, Vector3 point) => Publish(HapticEventKind.Cut, tissue, tool, point);

        static bool Publish(HapticEventKind kind, string tissue, string tool, Vector3 point)
        {
            var h = Hub;
            return h != null && h.Publish(new HapticContactEvent(kind, HapticHand.Right, tissue, tool, point, Vector3.up, 0f));
        }

        // Headless runs report which hooks fired; the counts include any synthetic self-test events.
        [RuntimeInitializeOnLoadMethod]
        static void ReportOnQuit()
        {
            if (Application.isBatchMode) Application.quitting += () => Debug.Log("DCL_HAPTICS_QUIT_COUNTS " + Counts());
        }

        internal static int Count(HapticEventKind kind)=>kindCounts[(int)kind];

        static string Counts() => "touch=" + kindCounts[0] + " cut=" + kindCounts[1] + " grasp=" + kindCounts[2] + " tension=" + kindCounts[3] + " release=" + kindCounts[4];

        public static void SelfTest()
        {
            if (Hub == null) throw new Exception("Haptics hub unavailable");
            // Events the preceding self-test drive produced through the real hooks, before the synthetic sequence.
            Debug.Log("DCL_HAPTICS_HOOK_COUNTS " + Counts());
            int before = Published, rejected = hub.RejectedCount;
            Contact(true, "skin", "scalpel", Vector3.zero);
            Contact(true, "skin", "scalpel", Vector3.forward * 0.01f);
            Contact(false, null, null, default);
            Contact(false, null, null, default);
            Contact(true, null, "scalpel", Vector3.zero);
            if (Published - before != 3 || hub.RejectedCount != rejected || touching) throw new Exception("Haptics touch/release sequence wrong: published=" + (Published - before));
            Contact(true, "spleen", "forceps", Vector3.zero);
            Contact(true, "organ", "forceps", Vector3.zero, true);
            StopAll();
            Cut("skin", "scalpel", Vector3.zero);
            if (touching || Published - before != 8 || hub.RejectedCount != rejected) throw new Exception("Haptics grasp/tension/stop/cut sequence wrong: published=" + (Published - before));
            Debug.Log("DCL_HAPTICS_SELF_TEST PASS adapters=" + hub.Adapters.Count + " touchRelease=true grasp=true tension=true cut=true stopReleases=true missingTissueIgnored=true device=false clinicalValidation=false");
        }
    }
}
