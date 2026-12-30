using System;
using System.Collections.Generic;
using UnityEngine;

namespace DigitalCadeva.Haptics
{
    public enum HapticEventKind { Touch, Cut, Grasp, Tension, Release }
    public enum HapticHand { Left, Right }

    /// <summary>Output tiers in rising cost order. See docs/HAPTIC_OUTPUT_MODULE.md.</summary>
    public enum HapticTier
    {
        Diagnostic = -1,
        ControllerVibration = 0,
        VibrotactileGlove = 1,
        GroundedForceStylus = 2,
        ForceFeedbackGlove = 3
    }

    /// <summary>
    /// One instrument/tissue contact sample. Procedure- and device-independent.
    /// SI units, world space. While a contact persists the source publishes it every frame;
    /// force adapters treat a missing sample as loss of contact.
    /// </summary>
    public readonly struct HapticContactEvent
    {
        public readonly HapticEventKind Kind;
        public readonly HapticHand Hand;
        public readonly string TissueId;
        public readonly string InstrumentId;
        public readonly Vector3 PointWorldMeters;
        /// <summary>Unit vector pointing out of the tissue.</summary>
        public readonly Vector3 NormalWorld;
        public readonly float PenetrationMeters;
        public readonly bool HasForceEstimate;
        public readonly float ForceEstimateNewtons;

        public HapticContactEvent(HapticEventKind kind, HapticHand hand, string tissueId, string instrumentId,
            Vector3 pointWorldMeters, Vector3 normalWorld, float penetrationMeters, float? forceEstimateNewtons = null)
        {
            Kind = kind; Hand = hand; TissueId = tissueId; InstrumentId = instrumentId;
            PointWorldMeters = pointWorldMeters; NormalWorld = normalWorld; PenetrationMeters = penetrationMeters;
            HasForceEstimate = forceEstimateNewtons.HasValue;
            ForceEstimateNewtons = forceEstimateNewtons ?? 0f;
        }

        public bool IsValid(out string reason)
        {
            reason = null;
            if (string.IsNullOrWhiteSpace(TissueId) || string.IsNullOrWhiteSpace(InstrumentId)) reason = "tissue and instrument id are required";
            else if (!Finite(PointWorldMeters) || !Finite(NormalWorld)) reason = "non-finite point or normal";
            // Unit-length check tolerance is float rounding slack, not a domain input.
            else if (Mathf.Abs(NormalWorld.sqrMagnitude - 1f) > 1e-3f) reason = "normal must be unit length";
            else if (!Finite(PenetrationMeters) || PenetrationMeters < 0f) reason = "penetration must be finite and non-negative";
            else if (HasForceEstimate && (!Finite(ForceEstimateNewtons) || ForceEstimateNewtons < 0f)) reason = "force estimate must be finite and non-negative";
            return reason == null;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
    }

    public interface IHapticOutputAdapter
    {
        HapticTier Tier { get; }
        string Name { get; }
        bool IsAvailable { get; }
        void Submit(in HapticContactEvent contact);
        /// <summary>Silence all output now (pause, stage change, quit).</summary>
        void StopAll();
    }

    /// <summary>
    /// The single integration point. Procedure code calls Publish from the main thread;
    /// adapters fan out to devices. Invalid events are rejected, and a faulting adapter
    /// never breaks the caller's frame.
    /// </summary>
    public sealed class HapticEventHub
    {
        private readonly List<IHapticOutputAdapter> _adapters = new List<IHapticOutputAdapter>();
        public IReadOnlyList<IHapticOutputAdapter> Adapters => _adapters;
        public event Action<HapticContactEvent> Published;
        public int RejectedCount { get; private set; }
        public int AdapterFaultCount { get; private set; }
        public string LastRejectReason { get; private set; }

        public void AddAdapter(IHapticOutputAdapter adapter) =>
            _adapters.Add(adapter ?? throw new ArgumentNullException(nameof(adapter)));

        public bool Publish(in HapticContactEvent contact)
        {
            if (!contact.IsValid(out var reason)) { RejectedCount++; LastRejectReason = reason; return false; }
            foreach (var adapter in _adapters)
            {
                if (!adapter.IsAvailable) continue;
                try { adapter.Submit(contact); }
                catch (Exception exception) { AdapterFaultCount++; Debug.LogException(exception); }
            }
            Published?.Invoke(contact);
            return true;
        }

        public void StopAll()
        {
            foreach (var adapter in _adapters)
            {
                try { adapter.StopAll(); }
                catch (Exception exception) { AdapterFaultCount++; Debug.LogException(exception); }
            }
        }
    }
}
