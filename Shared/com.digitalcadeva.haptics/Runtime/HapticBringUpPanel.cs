using UnityEngine;

namespace DigitalCadeva.Haptics
{
    /// <summary>
    /// On-screen bring-up tool for the day a device arrives. Lists every adapter with its
    /// availability, fires each cue on demand, and can publish a test contact plane every
    /// frame (this object's position and up axis) so a force device renders a virtual floor.
    /// Diagnostic only; it is not part of any procedure and makes no feel claim.
    /// </summary>
    public sealed class HapticBringUpPanel : MonoBehaviour
    {
        public HapticEventHub Hub { get; set; }
        public ForceRenderLoop ForceLoop { get; set; }
        /// <summary>Hand whose force device renders the test plane.</summary>
        public HapticHand TestPlaneHand { get; set; } = HapticHand.Right;
        private bool _testPlane;
        private long _lastTicks;
        private float _lastSampleTime, _measuredRate;

        private string _error;

        // Start, not Awake: Awake runs inside AddComponent, before the caller can assign Hub.
        private void Start()
        {
            if (Hub != null) return;
            try { Hub = HapticRig.CreateDefault(HapticProfile.LoadDefault()); }
            catch (System.Exception exception) { _error = exception.Message; Debug.LogException(exception); }
        }

        private void Update()
        {
            if (Hub == null) return;
            if (_testPlane) Publish(HapticEventKind.Touch, TestPlaneHand);
            if (ForceLoop == null) return;
            var elapsed = Time.unscaledTime - _lastSampleTime;
            if (elapsed < 1f) return; // one-second display refresh, not a domain input
            _measuredRate = (ForceLoop.TickCount - _lastTicks) / elapsed;
            _lastTicks = ForceLoop.TickCount; _lastSampleTime = Time.unscaledTime;
        }

        private void OnDisable()
        {
            _testPlane = false;
            Hub?.StopAll();
        }

        private void Publish(HapticEventKind kind, HapticHand hand) =>
            Hub.Publish(new HapticContactEvent(kind, hand, "bring-up-test", "bring-up-panel", transform.position, transform.up, 0f));

        private void OnGUI()
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("Haptic bring-up (untuned, no clinical validation)");
            if (Hub == null)
            {
                GUILayout.Label(_error == null ? "starting" : "no hub: " + _error);
                GUILayout.EndVertical();
                return;
            }
            foreach (var adapter in Hub.Adapters)
                GUILayout.Label("tier " + (int)adapter.Tier + "  " + adapter.Name + "  " + (adapter.IsAvailable ? "AVAILABLE" : "not available"));
            GUILayout.Label("rejected " + Hub.RejectedCount + "  adapter faults " + Hub.AdapterFaultCount);
            foreach (var hand in new[] { HapticHand.Left, HapticHand.Right })
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(hand.ToString());
                foreach (var kind in new[] { HapticEventKind.Touch, HapticEventKind.Cut, HapticEventKind.Grasp, HapticEventKind.Tension })
                    if (GUILayout.Button(kind.ToString())) Publish(kind, hand);
                GUILayout.EndHorizontal();
            }
            var plane = GUILayout.Toggle(_testPlane, "Force test plane at this object (up = out of tissue)");
            if (_testPlane && !plane) Publish(HapticEventKind.Release, TestPlaneHand);
            _testPlane = plane;
            if (ForceLoop != null && ForceLoop.Fault != null) GUILayout.Label("FORCE LOOP FAULT: " + ForceLoop.Fault.Message);
            if (ForceLoop != null)
                GUILayout.Label("force loop " + _measuredRate.ToString("F0") + " Hz, longest gap " +
                                (ForceLoop.MaxTickIntervalSeconds * 1000).ToString("F2") + " ms");
            if (GUILayout.Button("Stop all")) { _testPlane = false; Hub.StopAll(); }
            GUILayout.EndVertical();
        }
    }
}
