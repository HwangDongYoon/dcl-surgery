using System;
using System.Diagnostics;
using System.Threading;
using UnityEngine;

namespace DigitalCadeva.Haptics
{
    /// <summary>
    /// What a tier 2/3 vendor SDK adapter must provide. Both calls run on the force thread
    /// (or the SDK's servo callback), never on the Unity main thread.
    /// </summary>
    public interface IForceFeedbackDevice
    {
        HapticTier Tier { get; }
        bool TryReadPositionWorldMeters(out Vector3 position);
        void ApplyForceWorldNewtons(Vector3 force);
    }

    /// <summary>Immutable local contact model: a plane with a spring. Published at frame rate.</summary>
    public sealed class ForceProxySnapshot
    {
        public readonly bool Active;
        public readonly Vector3 PointWorldMeters;
        public readonly Vector3 NormalWorld;
        public readonly double PublishedAtSeconds;
        public ForceProxySnapshot(bool active, Vector3 pointWorldMeters, Vector3 normalWorld, double publishedAtSeconds)
        { Active = active; PointWorldMeters = pointWorldMeters; NormalWorld = normalWorld; PublishedAtSeconds = publishedAtSeconds; }
    }

    /// <summary>Lock-free frame-to-force-thread handoff: one immutable reference, swapped atomically.</summary>
    public sealed class ForceProxyChannel
    {
        private ForceProxySnapshot _latest;
        public ForceProxySnapshot Latest => Volatile.Read(ref _latest);
        public void Publish(ForceProxySnapshot snapshot) => Volatile.Write(ref _latest, snapshot);
    }

    /// <summary>Monotonic clock usable from any thread (UnityEngine.Time is main-thread only).</summary>
    public static class HapticClock
    {
        public static double NowSeconds => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    }

    /// <summary>
    /// Frame side of the force path: contact events become proxy snapshots.
    /// One adapter serves one hand (one device); events of the other hand are ignored.
    /// </summary>
    public sealed class ForceProxyAdapter : IHapticOutputAdapter
    {
        private readonly ForceProxyChannel _channel;
        private readonly Func<double> _clock;
        public ForceProxyAdapter(HapticTier tier, HapticHand hand, ForceProxyChannel channel, Func<double> clockSeconds = null)
        {
            Tier = tier; Hand = hand;
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            _clock = clockSeconds ?? (() => HapticClock.NowSeconds);
        }
        public HapticTier Tier { get; }
        public HapticHand Hand { get; }
        public string Name => "force-proxy-" + Tier + "-" + Hand;
        public bool IsAvailable => true;
        public void Submit(in HapticContactEvent contact)
        {
            if (contact.Hand != Hand) return;
            _channel.Publish(new ForceProxySnapshot(contact.Kind != HapticEventKind.Release,
                contact.PointWorldMeters, contact.NormalWorld, _clock()));
        }
        public void StopAll() => _channel.Publish(null);
    }

    /// <summary>
    /// High-rate side of the force path. Each Step reads the latest proxy and the device
    /// position and outputs a clamped spring-damper force along the contact normal.
    /// No proxy, a released proxy, a stale proxy or a failed device read all give zero force.
    /// After any zero-force state the force limit ramps up linearly from zero, so that
    /// re-contact with the device already below the plane cannot apply a step force.
    /// Untuned: stability and feel are unverified without hardware.
    /// </summary>
    public sealed class ForceRenderLoop
    {
        private readonly ForceProxyChannel _channel;
        private readonly IForceFeedbackDevice _device;
        private readonly Func<double> _clock;
        private readonly double _stiffness, _damping, _limit, _staleTimeout, _period, _engageRamp;
        private bool _engaged;
        private double _engagedAt;
        private Exception _fault;
        private ForceProxySnapshot _previousProxy;
        private double _previousDepth, _previousTime;
        private Thread _thread;
        private volatile bool _running;
        private long _ticks;

        public ForceRenderLoop(ForceProxyChannel channel, IForceFeedbackDevice device, HapticProfile profile, Func<double> clockSeconds = null)
        {
            _channel = channel ?? throw new ArgumentNullException(nameof(channel));
            _device = device ?? throw new ArgumentNullException(nameof(device));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            _clock = clockSeconds ?? (() => HapticClock.NowSeconds);
            _stiffness = profile.Require("haptics.force.proxy_stiffness", "N/m");
            _damping = profile.Require("haptics.force.proxy_damping", "N*s/m");
            _limit = profile.Require("haptics.force.limit", "N");
            _staleTimeout = profile.Require("haptics.force.proxy_stale_timeout", "s");
            _period = 1 / profile.Require("haptics.force.render_rate", "Hz");
            _engageRamp = profile.Require("haptics.force.engage_ramp_time", "s");
        }

        public long TickCount => Interlocked.Read(ref _ticks);
        private double _maxInterval;
        /// <summary>Longest gap between two ticks of the Start() thread since Start. Diagnostic only.</summary>
        public double MaxTickIntervalSeconds => Volatile.Read(ref _maxInterval);
        /// <summary>Exception that stopped the Start() thread, or null. The device was commanded to zero force. Start() clears it.</summary>
        public Exception Fault => Volatile.Read(ref _fault);
        public bool IsRunning => _running;

        /// <summary>One servo tick. A vendor SDK with its own scheduler calls this from its callback instead of Start.</summary>
        public Vector3 Step(double nowSeconds)
        {
            var force = Vector3.zero;
            var proxy = _channel.Latest;
            if (proxy != null && proxy.Active && nowSeconds - proxy.PublishedAtSeconds <= _staleTimeout &&
                _device.TryReadPositionWorldMeters(out var position))
            {
                double depth = Vector3.Dot(proxy.PointWorldMeters - position, proxy.NormalWorld);
                if (!_engaged) { _engaged = true; _engagedAt = nowSeconds; }
                var ramp = Math.Min(1, Math.Max(0, (nowSeconds - _engagedAt) / _engageRamp));
                var dt = nowSeconds - _previousTime;
                // Damp only within one published plane; a newly published plane would read as a velocity spike.
                var depthRate = ReferenceEquals(proxy, _previousProxy) && dt > 0 ? (depth - _previousDepth) / dt : 0;
                var magnitude = depth > 0 ? Math.Min(_limit * ramp, Math.Max(0, _stiffness * depth + _damping * depthRate)) : 0;
                if (double.IsNaN(magnitude)) magnitude = 0;
                force = proxy.NormalWorld * (float)magnitude;
                _previousProxy = proxy; _previousDepth = depth; _previousTime = nowSeconds;
            }
            else { _previousProxy = null; _engaged = false; }
            _device.ApplyForceWorldNewtons(force);
            Interlocked.Increment(ref _ticks);
            return force;
        }

        /// <summary>
        /// Test and fallback scheduler only: a yield-spin thread that occupies one core and is not real-time.
        /// With a real device, drive Step from the vendor SDK servo callback instead.
        /// </summary>
        public void Start()
        {
            if (_thread != null && _thread.IsAlive) return;
            Volatile.Write(ref _fault, null);
            _running = true;
            _thread = new Thread(Run) { IsBackground = true, Name = "DCL haptic force loop" };
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            _thread?.Join();
            _thread = null;
            _device.ApplyForceWorldNewtons(Vector3.zero);
        }

        private void Run()
        {
            var next = _clock();
            var previous = next;
            Volatile.Write(ref _maxInterval, 0);
            while (_running)
            {
                var now = _clock();
                if (now - previous > _maxInterval) Volatile.Write(ref _maxInterval, now - previous);
                previous = now;
                try { Step(now); }
                catch (Exception exception)
                {
                    // Never rethrow on this background thread: that can end the process. Report through Fault.
                    Volatile.Write(ref _fault, exception);
                    _running = false;
                    try { _device.ApplyForceWorldNewtons(Vector3.zero); } catch (Exception) { }
                    return;
                }
                next = Math.Max(next + _period, now); // do not burst to catch up after a stall
                // ponytail: yield-spin burns one core and is not real-time;
                // use the vendor SDK servo callback (call Step from it) once a device exists.
                while (_running && _clock() < next) Thread.Yield();
            }
        }
    }

    /// <summary>In-memory force device for tests. Records the last and the largest commanded force.</summary>
    public sealed class SimulatedForceDevice : IForceFeedbackDevice
    {
        private readonly object _gate = new object();
        private Vector3 _position, _lastForce;
        private float _maxForce;
        public SimulatedForceDevice(HapticTier tier) { Tier = tier; }
        public HapticTier Tier { get; }
        public bool ReadFails { get; set; }
        public Vector3 PositionWorldMeters { get { lock (_gate) return _position; } set { lock (_gate) _position = value; } }
        public Vector3 LastForceNewtons { get { lock (_gate) return _lastForce; } }
        public float MaxForceMagnitudeNewtons { get { lock (_gate) return _maxForce; } }
        public bool TryReadPositionWorldMeters(out Vector3 position)
        {
            lock (_gate) position = _position;
            return !ReadFails;
        }
        public void ApplyForceWorldNewtons(Vector3 force)
        {
            lock (_gate) { _lastForce = force; _maxForce = Mathf.Max(_maxForce, force.magnitude); }
        }
    }
}
