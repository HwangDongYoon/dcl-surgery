using System;
using System.Threading;
using UnityEngine;

namespace DigitalCadeva.Haptics
{
    /// <summary>
    /// Rigid device-to-world placement with uniform scale, set at calibration time.
    /// world = origin + rotation * (devicePosition * scale). Force keeps its magnitude.
    /// The values are calibration inputs supplied by the caller; none are built in.
    /// </summary>
    public sealed class HapticWorkspaceMapping
    {
        public readonly Vector3 OriginWorldMeters;
        public readonly Quaternion Rotation;
        public readonly float Scale;
        public static readonly HapticWorkspaceMapping Identity = new HapticWorkspaceMapping(Vector3.zero, Quaternion.identity, 1f);

        public HapticWorkspaceMapping(Vector3 originWorldMeters, Quaternion rotation, float scale)
        {
            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale <= 0f) throw new ArgumentOutOfRangeException(nameof(scale));
            OriginWorldMeters = originWorldMeters; Rotation = rotation.normalized; Scale = scale;
        }

        public Vector3 DeviceToWorld(Vector3 devicePositionMeters) => OriginWorldMeters + Rotation * (devicePositionMeters * Scale);
        public Vector3 WorldForceToDevice(Vector3 worldForceNewtons) => Quaternion.Inverse(Rotation) * worldForceNewtons;
    }

    /// <summary>Wraps a vendor device that works in its own frame. Mapping can be changed from the main thread at any time.</summary>
    public sealed class MappedForceDevice : IForceFeedbackDevice
    {
        private readonly IForceFeedbackDevice _raw;
        private HapticWorkspaceMapping _mapping;
        private HapticWorkspaceMapping _tickMapping; // force thread only: the mapping the last read used
        public MappedForceDevice(IForceFeedbackDevice rawDevice, HapticWorkspaceMapping mapping)
        {
            _raw = rawDevice ?? throw new ArgumentNullException(nameof(rawDevice));
            Mapping = mapping;
        }
        public HapticTier Tier => _raw.Tier;
        public HapticWorkspaceMapping Mapping
        {
            get => Volatile.Read(ref _mapping);
            set => Volatile.Write(ref _mapping, value ?? throw new ArgumentNullException(nameof(value)));
        }
        public bool TryReadPositionWorldMeters(out Vector3 position)
        {
            _tickMapping = Mapping; // one snapshot per tick: read and apply use the same frame
            var ok = _raw.TryReadPositionWorldMeters(out var device);
            position = _tickMapping.DeviceToWorld(device);
            return ok;
        }
        public void ApplyForceWorldNewtons(Vector3 force) =>
            _raw.ApplyForceWorldNewtons((_tickMapping ?? Mapping).WorldForceToDevice(force));
    }

    /// <summary>One-call setup so an application needs no knowledge of the adapters.</summary>
    public static class HapticRig
    {
        /// <summary>
        /// Hub with every tier listed: controller vibration (active only when an XR controller is present),
        /// a null/log sink, and visible placeholders for the device tiers that have no adapter yet.
        /// </summary>
        public static HapticEventHub CreateDefault(HapticProfile profile, Action<string> log = null)
        {
            var hub = new HapticEventHub();
            hub.AddAdapter(new XRControllerVibrationAdapter(new HapticCueMapper(profile)));
            hub.AddAdapter(new UnavailableHapticAdapter(HapticTier.VibrotactileGlove, "vibrotactile-glove", "no vendor adapter; no device purchased"));
            hub.AddAdapter(new UnavailableHapticAdapter(HapticTier.GroundedForceStylus, "force-stylus", "no vendor adapter; call HapticRig.AttachForceDevice when one exists"));
            hub.AddAdapter(new UnavailableHapticAdapter(HapticTier.ForceFeedbackGlove, "force-glove", "no vendor adapter; no device purchased"));
            hub.AddAdapter(new NullHapticAdapter(log));
            return hub;
        }

        /// <summary>
        /// Connects a force device held in the given hand. Returns the loop; the caller either calls Start()/Stop()
        /// or drives Step() from the vendor SDK servo callback.
        /// </summary>
        public static ForceRenderLoop AttachForceDevice(HapticEventHub hub, IForceFeedbackDevice device, HapticHand hand, HapticProfile profile)
        {
            if (hub == null) throw new ArgumentNullException(nameof(hub));
            if (device == null) throw new ArgumentNullException(nameof(device));
            var channel = new ForceProxyChannel();
            hub.AddAdapter(new ForceProxyAdapter(device.Tier, hand, channel));
            return new ForceRenderLoop(channel, device, profile);
        }
    }
}
