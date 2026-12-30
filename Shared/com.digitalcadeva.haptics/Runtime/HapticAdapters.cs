using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace DigitalCadeva.Haptics
{
    public readonly struct VibrationCue
    {
        public readonly HapticHand Hand;
        /// <summary>Fraction of device full scale, 0-1.</summary>
        public readonly float Amplitude;
        public readonly float DurationSeconds;
        public VibrationCue(HapticHand hand, float amplitude, float durationSeconds)
        { Hand = hand; Amplitude = amplitude; DurationSeconds = durationSeconds; }
    }

    /// <summary>Contact event to vibration cue. All numbers come from the haptic profile.</summary>
    public sealed class HapticCueMapper
    {
        private readonly Dictionary<HapticEventKind, VibrationCue> _cues = new Dictionary<HapticEventKind, VibrationCue>();

        public HapticCueMapper(HapticProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var limit = profile.Require("haptics.vibration.amplitude_limit", "ratio");
            foreach (var kind in new[] { HapticEventKind.Touch, HapticEventKind.Cut, HapticEventKind.Grasp, HapticEventKind.Tension })
            {
                var prefix = "haptics.vibration." + kind.ToString().ToLowerInvariant();
                _cues[kind] = new VibrationCue(default, (float)Math.Min(limit, profile.Require(prefix + ".amplitude", "ratio")),
                    (float)profile.Require(prefix + ".duration", "s"));
            }
        }

        /// <summary>Release has no cue.</summary>
        public bool TryMap(in HapticContactEvent contact, out VibrationCue cue)
        {
            if (!_cues.TryGetValue(contact.Kind, out var template)) { cue = default; return false; }
            cue = new VibrationCue(contact.Hand, template.Amplitude, template.DurationSeconds);
            return true;
        }
    }

    /// <summary>Counts events and optionally logs them. Default when no device is connected.</summary>
    public sealed class NullHapticAdapter : IHapticOutputAdapter
    {
        private readonly Action<string> _log;
        public NullHapticAdapter(Action<string> log = null) { _log = log; }
        public HapticTier Tier => HapticTier.Diagnostic;
        public string Name => "null-log";
        public bool IsAvailable => true;
        public int SubmittedCount { get; private set; }
        public void Submit(in HapticContactEvent contact)
        {
            SubmittedCount++;
            _log?.Invoke("haptic " + contact.Kind + " " + contact.Hand + " " + contact.InstrumentId + "->" + contact.TissueId +
                         " penetration_m=" + contact.PenetrationMeters);
        }
        public void StopAll() { }
    }

    /// <summary>Records what a vibration device of the given tier would receive. For tests and demos without hardware.</summary>
    public sealed class SimulatedHapticAdapter : IHapticOutputAdapter
    {
        private readonly HapticCueMapper _mapper;
        public readonly List<HapticContactEvent> Events = new List<HapticContactEvent>();
        public readonly List<VibrationCue> Cues = new List<VibrationCue>();
        public SimulatedHapticAdapter(HapticTier tier, HapticCueMapper mapper)
        { Tier = tier; _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper)); }
        public HapticTier Tier { get; }
        public string Name => "simulated-" + Tier;
        public bool IsAvailable => true;
        public int StopCount { get; private set; }
        public void Submit(in HapticContactEvent contact)
        {
            Events.Add(contact);
            if (_mapper.TryMap(contact, out var cue)) Cues.Add(cue);
        }
        public void StopAll() => StopCount++;
    }

    /// <summary>
    /// Tier 0. Controller vibration through the engine XR device API, which the OpenXR
    /// plug-in serves. No package dependency. Unverified on hardware.
    /// </summary>
    public sealed class XRControllerVibrationAdapter : IHapticOutputAdapter
    {
        private readonly HapticCueMapper _mapper;
        public XRControllerVibrationAdapter(HapticCueMapper mapper) { _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper)); }
        public HapticTier Tier => HapticTier.ControllerVibration;
        public string Name => "xr-controller-vibration";
        public bool IsAvailable => Supports(Device(HapticHand.Left)) || Supports(Device(HapticHand.Right));

        public void Submit(in HapticContactEvent contact)
        {
            var device = Device(contact.Hand);
            // Channel index is an identifier (first actuator), not a tuning input.
            if (_mapper.TryMap(contact, out var cue) && Supports(device))
                device.SendHapticImpulse(0u, cue.Amplitude, cue.DurationSeconds);
        }

        public void StopAll()
        {
            Device(HapticHand.Left).StopHaptics();
            Device(HapticHand.Right).StopHaptics();
        }

        private static InputDevice Device(HapticHand hand) =>
            InputDevices.GetDeviceAtXRNode(hand == HapticHand.Left ? XRNode.LeftHand : XRNode.RightHand);

        private static bool Supports(InputDevice device) =>
            device.isValid && device.TryGetHapticCapabilities(out var capabilities) && capabilities.supportsImpulse;
    }

    /// <summary>
    /// Placeholder for a device tier whose vendor SDK adapter does not exist yet.
    /// It is never available, so the hub skips it; listing it keeps the missing tier visible.
    /// </summary>
    public sealed class UnavailableHapticAdapter : IHapticOutputAdapter
    {
        public UnavailableHapticAdapter(HapticTier tier, string name, string reason)
        { Tier = tier; Name = name; Reason = reason; }
        public HapticTier Tier { get; }
        public string Name { get; }
        public string Reason { get; }
        public bool IsAvailable => false;
        public void Submit(in HapticContactEvent contact) =>
            throw new NotSupportedException(Name + " is not implemented: " + Reason);
        public void StopAll() { }
    }
}
