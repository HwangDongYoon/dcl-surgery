using System;
using System.Collections.Generic;
using UnityEngine;

namespace DigitalCadeva.Haptics
{
    [Serializable]
    public sealed class HapticParameter
    {
        public string id;
        public double value;
        public string unit;
        public string classification;
        public string sourceId;
        public string uncertainty;
        public string rationale;
        public string consumer;
    }

    [Serializable]
    internal sealed class HapticSource
    {
        public string id;
        public string kind;
        public string title;
        public string url;
        public string limitation;
    }

    [Serializable]
    internal sealed class HapticProfileDocument
    {
        public int schemaVersion;
        public string profileVersion;
        public bool clinicalValidation;
        public string limitation;
        public HapticParameter[] parameters;
        public HapticSource[] sources;
    }

    /// <summary>
    /// Unit-checked haptic output inputs with provenance. Every value is an engineering
    /// placeholder until tuned on hardware. No clinical validity or tissue-feel claim.
    /// </summary>
    public sealed class HapticProfile
    {
        public const string ResourcePath = "Haptics/haptic_profile";
        private static readonly HashSet<string> Units = new HashSet<string> { "ratio", "s", "Hz", "N", "N/m", "N*s/m" };
        private static readonly HashSet<string> Classes = new HashSet<string> { "measured", "engineering", "derived" };
        private readonly Dictionary<string, HapticParameter> _parameters = new Dictionary<string, HapticParameter>(StringComparer.Ordinal);
        public string ProfileVersion { get; }
        public bool ClinicalValidation => false;

        private HapticProfile(HapticProfileDocument document)
        {
            if (document == null || document.schemaVersion != 1 || string.IsNullOrWhiteSpace(document.profileVersion) ||
                string.IsNullOrWhiteSpace(document.limitation) || document.parameters == null || document.parameters.Length == 0 ||
                document.sources == null)
                throw new ArgumentException("A versioned haptic profile is required.");
            if (document.clinicalValidation)
                throw new ArgumentException("This module carries no clinical validation; clinicalValidation must be false.");
            ProfileVersion = document.profileVersion;
            var sources = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in document.sources)
                if (source == null || string.IsNullOrWhiteSpace(source.id) || string.IsNullOrWhiteSpace(source.kind) ||
                    string.IsNullOrWhiteSpace(source.title) || string.IsNullOrWhiteSpace(source.limitation) || !sources.Add(source.id))
                    throw new ArgumentException("Complete, unique haptic source records are required.");
            foreach (var p in document.parameters)
            {
                if (p == null || string.IsNullOrWhiteSpace(p.id) || string.IsNullOrWhiteSpace(p.uncertainty) ||
                    string.IsNullOrWhiteSpace(p.rationale) || string.IsNullOrWhiteSpace(p.consumer) ||
                    double.IsNaN(p.value) || double.IsInfinity(p.value) || _parameters.ContainsKey(p.id))
                    throw new ArgumentException("Finite, uniquely named haptic parameters with provenance are required.");
                if (!Units.Contains(p.unit ?? string.Empty) || !Classes.Contains(p.classification ?? string.Empty) || !sources.Contains(p.sourceId ?? string.Empty))
                    throw new ArgumentException("Unknown unit, classification or source: " + p.id);
                if (p.unit == "ratio" ? (p.value < 0 || p.value > 1) : p.value <= 0)
                    throw new ArgumentException("Out-of-range haptic parameter: " + p.id);
                _parameters.Add(p.id, p);
            }
        }

        public static HapticProfile FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Profile JSON is required.", nameof(json));
            return new HapticProfile(JsonUtility.FromJson<HapticProfileDocument>(json));
        }

        public static HapticProfile LoadDefault()
        {
            var asset = Resources.Load<TextAsset>(ResourcePath);
            if (asset == null) throw new InvalidOperationException(ResourcePath + " is missing.");
            return FromJson(asset.text);
        }

        public double Require(string id, string unit)
        {
            if (!_parameters.TryGetValue(id, out var parameter) || parameter.unit != unit)
                throw new ArgumentException("Missing haptic parameter or unit mismatch: " + id);
            return parameter.value;
        }
    }
}
