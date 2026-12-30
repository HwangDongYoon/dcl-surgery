using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VetLabXR.Redesign.Spatial;

namespace DCL.Surgery
{
    /// <summary>Render-only authored glove and operative instrument, joined by a metric grip frame.
    /// All presentation dimensions, poses and materials are supplied by the registered caller config.</summary>
    // Runs before the session and world scripts so the idle sway applied in LateUpdate is removed before anything reads or poses the hand.
    [DefaultExecutionOrder(-1000)]
    public sealed class OperativeToolHand : MonoBehaviour
    {
        public enum Attachment { None, Swab, Cloth, Thread, PovidoneSwab, Gauze, Suction }
        // Explicit per-tool grip. Pencil = original web/shaft registration; Ring = thumb and ring finger in the finger rings;
        // Palmed = no finger in a ring, ring handles in the palm (issue #111). Grips[0] is the default; more entries are user-selectable.
        public enum GripMode { Pencil, Ring, Palmed }
        [Serializable] public sealed class Tool
        {
            public string Resource;
            public Vector3 GripAnchor, TipAnchor;
            public float Scale, HoverCurl, ContactCurl;
            public Attachment Attachment;
            public GripMode[] Grips;
            [NonSerialized] public GripMode ActiveGrip;
        }
        [Serializable] public sealed class Config
        {
            public string HandResource;
            public bool LeftHand;
            public Transform SurgeonView;
            public float PressedAlpha, HoverAlpha, TyingAlpha, ForearmFadeRatio, MaximumRingOffset;
            public int RingCurlSteps;
            public float MaximumFingerFlexScale, MaximumThumbOppositionDegrees;
            public float RingIndexExtension, RingSupportFlexMax, RingContactTolerance;
            public int RingSupportSteps, RingSupportIterations;
            public float PalmedIndexCurl = float.NaN, PalmedContactTolerance = float.NaN, PalmedPenetrationTolerance = float.NaN;
            public float NeedleWristFollow=float.NaN,NeedleWristRollRange=float.NaN,ScissorsApproachDegrees=float.NaN,SwabRollDegrees=float.NaN,SwabYawDegrees=float.NaN,SwabLiftDegrees=float.NaN;
            public Tool[] Tools;
            public Tool ClampTool;
            public float ApproachDegrees, ApproachYawDegrees, ContactPitchDegrees, HoverLift, MinimumClearance, PoseResponse;
            public Color SteelColor, DarkSteelColor, GoldColor, SwabColor, PovidoneSwabColor, DrapeColor, ThreadColor;
            public float GloveSmoothness, SteelSmoothness, SteelMetallic, NonMetallic, SeamShade, RatchetGloss;
            public Action<Material> GloveDetail, SteelDetail; // fine surface for close views (N428)
            public Vector3 SwabScale, ClothScale;
            public Vector3 GauzeSize; // half width and half thickness of the pressed pad, length of the loose end behind the fingers
            public float GauzePleat, GauzeWeavePeriod; public Material GauzeMaterial;
            public float ThreadRadius, ThreadTubeRadius;
            public int ThreadSegments;
            public int SkinParallelChunks;
        }
        private Config config;
        private Transform poseRoot, grip, handRoot, toolVisual;
        private SourceMetricFkRig sourceRig;
        private FullInfluenceHandSkin sourceSkin;
        private MetricHandContact sourceContact;
        private MetricFingerJointBinding[] supportRelaxedJoints;
        private int[] supportPadVertices;
        private FullInfluenceHandSurface supportSurface;
        private int supportVertex=-1;
        private bool supportThread;
        private Func<float,float,float> supportHeight;private Func<float,float,float,float> supportHeightAbove;private Vector3[] supportPoints;private object supportSurfaceState; // identifies the surface state behind supportHeight; null means unknown, so the pose is rebuilt every call
        private Vector3 initialRigPosition;
        private Mesh originalMesh;
        private int[] handVertices;
        private int thumbVertex, indexVertex;
        private Renderer surfaceRenderer; private Material[] originalMaterials;
        private Material[] sourceMaterials;
        private float opacity = -1;
        private Material[] fadeMaterials;
        private readonly List<Material> instrumentFadeMaterials = new List<Material>();
        private Renderer[] instrumentRenderers = Array.Empty<Renderer>();
        private Tool current;
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private readonly List<Vector2> clearanceArcs = new List<Vector2>(), clearanceScratch = new List<Vector2>();
        private Vector3 tipLocal, rearLocal;
        private Vector3 surgeonDirection, surfaceOrigin, surfaceNormalForPose;
        private float curl;
        private int selected = -1, webVertex = -1;
        private bool clamped, initialized, posed;
        private bool supportContact;
        // Last fully posed inputs: the CPU skin is skipped while they repeat and the curl blend has settled.
        private (Vector3 point,Vector3 normal,Vector3 toward,bool pressed,int tool,bool support,bool thread,object resource,Vector3 surgeon,object surface,float leastPitch) poseCacheKey;
        // Radians. How steep the tool must stand at least, so that it passes over what lies between its tip and the hand (N165). Set before each pose.
        internal float LeastPitch;private bool poseCacheValid;
        private bool supportPoseUsed;
        // Ring grip (ported from 2fd6d773): ring and little fingers have no authored flexion reference, so each joint reuses the
        // original index finger's per-joint flexion delta (engineering proxy). The middle finger starts the same way until the
        // selection-time solve below replaces it (and the index) with the support/shank placement.
        private MetricFingerJointBinding[] ringOtherJoints;private Quaternion[] otherFingerDelta;
        private bool ringGrip, ringPoseUsed;
        private Vector3 ringLocalA, ringLocalB;
        private float ringThumbCurl, ringFingerCurl;
        // Index rests on a shank and the middle finger supports the ring-finger ring. Both are solved once per ring-tool
        // selection as control rotations (indexControls/middleControls), then reused unchanged for every pose.
        private int[] indexControls, middleControls, indexFingerVertices, middleFingerVertices, middleDistalVertices;
        private Quaternion[] middleBaseline, ringFingerPose;
        private bool ringFingersSolved;
        private Vector3 ringIndexDirection;
        private readonly List<InstrumentProxy> instrumentProxies = new List<InstrumentProxy>();
        public float RingIndexGap { get; private set; }
        public float RingMiddleGap { get; private set; }
        public float RingFingerPenetration { get; private set; }
        // Authored instrument parts as analytic proxies in poseRoot space, from their mesh bounds (shanks: from their readable mesh):
        // finger ring = torus, handle shank = tapered segments through its authored cross sections (radius Minor at A, Major at B),
        // box lock = ellipsoid.
        private struct InstrumentProxy
        {
            public int Kind; public string Name; public Vector3 A, B, Axis; public float Major, Minor;
            // Nearest surface point (exact for torus and capsule; one normal step for the ellipsoid).
            public Vector3 Closest(Vector3 p)
            {
                if (Kind == 0)
                {
                    var radial = Vector3.ProjectOnPlane(p - A, Axis);
                    var tube = A + (radial == Vector3.zero ? Vector3.ProjectOnPlane(Vector3.right, Axis).normalized : radial.normalized) * Major;
                    return tube + (p - tube).normalized * Minor;
                }
                if (Kind == 1) { var ab = B - A; float t = Mathf.Clamp01(Vector3.Dot(p - A, ab) / ab.sqrMagnitude); var axis = A + ab * t; return axis + (p - axis).normalized * Mathf.Lerp(Minor, Major, t); }
                return EllipsoidClosest(p);
            }
            public float Distance(Vector3 p)
            {
                if (Kind == 0) { var d = p - A; float h = Vector3.Dot(d, Axis); float radial = (d - Axis * h).magnitude - Major; return Mathf.Sqrt(radial * radial + h * h) - Minor; }
                if (Kind == 1) { var ab = B - A; float t = Mathf.Clamp01(Vector3.Dot(p - A, ab) / ab.sqrMagnitude); return Vector3.Distance(p, A + ab * t) - Mathf.Lerp(Minor, Major, t); }
                // Ellipsoid: Euclidean distance to the exact closest surface point (issue #111 proxy review: the former scaled radial
                // distance read up to 0.57 mm deeper than the authored box-lock mesh, whose vertices lie on this ellipsoid).
                var q = new Vector3((p.x - A.x) / B.x, (p.y - A.y) / B.y, (p.z - A.z) / B.z);
                return (q.sqrMagnitude < 1 ? -1 : 1) * Vector3.Distance(p, EllipsoidClosest(p));
            }
            // Closest point on the ellipsoid (centre A, semi-axes B): x_i = B_i^2 y_i / (t + B_i^2), with t the root of
            // F(t) = sum (B_i y_i / (t + B_i^2))^2 - 1. F is convex and decreasing for t > -min B_i^2, and F >= 0 at
            // t0 = -m^2 + m |y_m| (m = smallest semi-axis), so Newton steps from t0 rise monotonically to the root (inside and
            // outside points). bisectionSteps > 0 instead brackets the root by bisection (self-test reference only).
            public Vector3 EllipsoidClosest(Vector3 p, int bisectionSteps = 0)
            {
                var y = p - A; var semi = B; var e2 = new Vector3(B.x * B.x, B.y * B.y, B.z * B.z);
                int small = B.x <= B.y && B.x <= B.z ? 0 : B.y <= B.z ? 1 : 2;
                float F(float t) { float sum = 0; for (int i = 0; i < 3; i++) { float r = semi[i] * y[i] / (t + e2[i]); sum += r * r; } return sum - 1; }
                float root;
                if (bisectionSteps > 0)
                {
                    float lo = -e2[small], hi = Mathf.Max(B.x, Mathf.Max(B.y, B.z)) * y.magnitude;
                    for (int iteration = 0; iteration < bisectionSteps; iteration++) { float mid = (lo + hi) * .5f; if (F(mid) > 0) lo = mid; else hi = mid; }
                    root = (lo + hi) * .5f;
                }
                else
                {
                    // Outside points have F(0) > 0, so t = 0 is also left of the root and much nearer to it.
                    root = Mathf.Max(-e2[small] + semi[small] * Mathf.Abs(y[small]), F(0) > 0 ? 0 : float.NegativeInfinity);
                    for (int iteration = 0; iteration < EllipsoidNewtonSteps; iteration++)
                    {
                        float value = -1, slope = 0;
                        for (int i = 0; i < 3; i++) { float den = root + e2[i]; if (den <= 0) continue; float r = semi[i] * y[i] / den; value += r * r; slope -= 2 * r * r / den; }
                        if (value <= 0 || slope >= 0) break;
                        root -= value / slope;
                    }
                }
                var x = Vector3.zero;
                for (int i = 0; i < 3; i++) x[i] = root + e2[i] > 0 ? e2[i] * y[i] / (root + e2[i]) : 0;
                return A + x;
            }
            // ponytail: fixed Newton step count, compared against 48-step bisection in the palmed self-test (DCL_ELLIPSOID_NEWTON).
            public const int EllipsoidNewtonSteps = 12;
        }
        // Palmed grip (issue #111). Ring geometry comes from the authored renderer bounds in poseRoot space; the hand witnesses
        // are original skin vertices chosen once from bone weights. No new mesh, scale or finger length.
        private bool palmedGrip;
        private Vector3 instrumentNormalLocal, boxLockLocal;
        private float ringOuterRadius, ringHalfThickness;
        private int thenarVertex = -1, ringProximalVertex = -1, littleProximalVertex = -1;
        private int[] palmedFingerVertices = Array.Empty<int>(), palmedThumbVertices = Array.Empty<int>(), thumbPadVertices = Array.Empty<int>();
        private int[] thenarVertices = Array.Empty<int>(), ringProximalVertices = Array.Empty<int>(), littleProximalVertices = Array.Empty<int>();
        private float palmedThumbCurl, palmedFingerCurl;
        private bool thenarOnA, palmedAimed;
        private float lastPalmedSide, palmedSide, palmedLift; // 0 until the selection fixes the ring assignment and plane side
        private int[] dominantBoneOf;
        // Recorded once at selection (as for the ring grip): the index direction that sets the in-plane turn, and the aimed
        // index MCP (7) and thumb MCP (4) control rotations, reused unchanged for every pose.
        private Vector3 palmedIndexDirection; private Quaternion palmedIndexAim;
        private struct PalmedSolution { public float Thumb, Finger, Side, Lift; public bool OnA; public Quaternion Aim; public Vector3 IndexDirection; }
        private readonly Dictionary<string, PalmedSolution> palmedSolutions = new Dictionary<string, PalmedSolution>(); // key: tool resource
        private struct RingSolution { public float Thumb, Finger; public Vector3 IndexDirection; public Quaternion[] Pose; public bool FromFile; }
        private readonly Dictionary<Tool, RingSolution> ringSolutions = new Dictionary<Tool, RingSolution>(); // by reference: a tool's settings do not change
        private Quaternion supportRestRotation,bareRotation;
        // Prep cotton between thumb and index, with no instrument.
        private bool FingerCotton => !LeftHand && !supportContact && (selected == 2 || selected == 9) && current != null && string.IsNullOrEmpty(current.Resource);
        private Vector3 supportTarget;
        // Idle sway (user review 2026-11-08: the hands looked frozen): after each frame's pose, the hand turns by a fraction of a degree
        // about the instrument tip (operative) or the skin contact (support), so the working point never moves. Set from SurgeryWorld; 0 disables.
        public static float IdleSwayDegrees, IdleSwayHz;
        private Vector3 swayBasePosition;private Quaternion swayBaseRotation;private bool swayed,swayOnSupport;private float swayPhase=-1;
        private void RestoreSway(){if(swayed&&poseRoot!=null){poseRoot.SetPositionAndRotation(swayBasePosition,swayBaseRotation);swayed=false;}}
        private void Update()=>RestoreSway();
        private void LateUpdate(){Sway();UpdateForearmFade();}
        private void Sway()
        {
            RestoreSway();
            if(IdleSwayDegrees<=0||IdleSwayHz<=0||Application.isBatchMode||!initialized||poseRoot==null||!poseRoot.gameObject.activeInHierarchy)return;
            if(swayPhase<0)swayPhase=LeftHand?2.1f:0.7f;
            swayBasePosition=poseRoot.position;swayBaseRotation=poseRoot.rotation;
            float t=Time.time*IdleSwayHz*Mathf.PI*2+swayPhase;
            var pivot=swayOnSupport?supportTarget:WorkingTip;
            var sway=Quaternion.AngleAxis(IdleSwayDegrees*Mathf.Sin(t),Vector3.right)*Quaternion.AngleAxis(IdleSwayDegrees*0.7f*Mathf.Sin(t*1.37f+1.1f),Vector3.forward);
            poseRoot.SetPositionAndRotation(pivot+sway*(swayBasePosition-pivot),sway*swayBaseRotation);swayed=true;
        }
        public Vector3 SupportWitness=>supportThread?(ThumbWitness+sourceSkin.WorldVertex(indexVertex))*.5f:sourceSkin.WorldVertex(supportVertex<0?indexVertex:supportVertex);
        internal Vector3 SupportTargetForTest=>supportTarget;
        public Vector3 ThumbWitness=>sourceSkin.WorldVertex(thumbVertex);
        internal Vector3[] SkinVerticesForTest=>sourceSkin.OutputMesh.vertices;
        public Vector3 Wrist=>sourceRig.SkinBone(2).position;
        public Vector3 SupportDorsal=>Vector3.Cross(sourceRig.SkinBone(19).position-Wrist,sourceRig.SkinBone(7).position-Wrist).normalized;
        public Vector3 Forearm=>sourceRig.SkinBone(0).position;
        public Vector3 WorkingDirection=>poseRoot.forward;
        public Vector3? SupportOrigin { private get; set; }
        public bool HoldingTool => initialized && current != null && poseRoot.gameObject.activeSelf;
        public bool ForearmVisible => HoldingTool && sourceSkin.OutputTransform.gameObject.activeInHierarchy;
        // The assist hand is lifted by this distance, so it is measured with each pose; the working hand is only checked, so its distance
        // is measured on the pose it was asked for, when a check reads it.
        public float SurfaceClearance { get { if (clearanceDue) { clearanceDue = false; surfaceClearance = MinimumGloveDistance(surfaceOrigin, surfaceNormalForPose, clearanceFrame); } return surfaceClearance; } private set { clearanceDue = false; surfaceClearance = value; } }
        private float surfaceClearance; private bool clearanceDue; private Matrix4x4 clearanceFrame;
        public Vector3 WorkingTip => poseRoot == null ? transform.position : poseRoot.TransformPoint(tipLocal);
        public Vector3 GripPosition => grip == null ? transform.position : grip.position;
        public int SelectedTool => selected;
        public int DeformedMeshCount => sourceSkin == null ? 0 : 1;
        public bool LeftHand => config.LeftHand;
        public float Opacity => opacity;

        public void Initialize(Config value)
        {
            if(value==null||!float.IsFinite(value.ScissorsApproachDegrees)||!float.IsFinite(value.SwabRollDegrees)||!float.IsFinite(value.SwabYawDegrees)||!float.IsFinite(value.SwabLiftDegrees)||!float.IsFinite(value.NeedleWristRollRange)||value.NeedleWristRollRange<0||value.NeedleWristRollRange>360||!float.IsFinite(value.NeedleWristFollow)||value.NeedleWristFollow<0||value.NeedleWristFollow>1)throw new ArgumentException("Explicit bounded needle wrist display follow required");
            if (initialized) throw new InvalidOperationException("Operative hand initialized twice.");
            config = value ?? throw new ArgumentNullException(nameof(value));
            if (config.PressedAlpha <= 0 || config.PressedAlpha >= 1 || config.HoverAlpha <= 0 || config.HoverAlpha > 1 || config.TyingAlpha <= 0 || config.TyingAlpha >= 1 || config.ForearmFadeRatio <= 0 || config.ForearmFadeRatio > 1 || config.ThreadSegments < 3 || config.Tools == null || config.SkinParallelChunks<1 || config.SkinParallelChunks>32)
                throw new ArgumentException("Operative hand needs positive registered dimensions and valid profiles.");
            foreach (var tool in config.Tools) ValidateGrips(tool);
            ValidateGrips(config.ClampTool);
            if (Array.Exists(config.Tools, t => t != null && Array.IndexOf(t.Grips, GripMode.Palmed) >= 0)
                && (!(config.PalmedIndexCurl >= 0 && config.PalmedIndexCurl <= 1) || !(config.PalmedContactTolerance > 0) || !(config.PalmedPenetrationTolerance >= 0)))
                throw new ArgumentException("Palmed grip needs registered index curl and contact/penetration tolerances.");
            poseRoot = Child("Operative tool and hand", transform);
            grip = Child("HandGripAnchor", poseRoot);
            handRoot = Child("Authored gripping glove", grip);
            BuildHand();
            poseRoot.gameObject.SetActive(false);
            initialized = true;
        }

        private void BuildHand()
        {
            var source = Resources.Load<GameObject>(config.HandResource);
            if (source == null) throw new InvalidOperationException("Missing original handtie pair: " + config.HandResource);
            var instance = Instantiate(source);
            var suffix = config.LeftHand ? "LEFT operative glove248" : "RIGHT operative glove248";
            foreach (var skin in instance.GetComponentsInChildren<FullInfluenceHandSkin>(true))
                if (skin.name.EndsWith(suffix, StringComparison.Ordinal)) sourceSkin = skin;
            if (sourceSkin == null) throw new InvalidOperationException("Original left/right handtie renderer missing.");
            sourceSkin.SetParallelChunks(config.SkinParallelChunks);
            sourceRig = sourceSkin.GetComponentInParent<SourceMetricFkRig>(true);
            sourceRig.transform.SetParent(handRoot, true);
            instance.SetActive(false); Destroy(instance);
            originalMesh = sourceSkin.GetComponent<SkinnedMeshRenderer>().sharedMesh;
            // The original lower-arm bones are 0/1. Measure the hand, not a cuff beside the curved patient.
            var surface = new List<int>();
            var dominantBones=new int[originalMesh.vertexCount];
            using (var counts = originalMesh.GetBonesPerVertex())
            using (var weights = originalMesh.GetAllBoneWeights())
            {
                int offset = 0;
                for (int vertex = 0; vertex < counts.Length; vertex++)
                {
                    var dominant = weights[offset];
                    for (int weight = 0; weight < counts[vertex]; weight++)
                    { var candidate = weights[offset++]; if (candidate.weight > dominant.weight) dominant = candidate; }
                    dominantBones[vertex]=dominant.boneIndex;
                    if (dominant.boneIndex >= 2) surface.Add(vertex);
                }
            }
            handVertices = surface.ToArray(); dominantBoneOf = dominantBones;
            var fingers = JsonUtility.FromJson<MetricFingerInputBinding>(Resources.Load<TextAsset>("ProcedureHands/Original323/source323-metric-finger-input-f").text);
            var contacts = JsonUtility.FromJson<MetricContactPackageBinding>(Resources.Load<TextAsset>("ProcedureHands/Original323/source323-metric-contact-a").text);
            var binding = Array.Find(contacts.hands, h => h.renderer == sourceSkin.name);
            sourceContact = new MetricHandContact(sourceSkin, originalMesh,
                Array.Find(fingers.hands, h => h.renderer == sourceSkin.name), binding);
            thumbVertex = Array.Find(binding.candidates, c => c.digit == "thumb").unityVertexIndex;
            indexVertex = Array.Find(binding.candidates, c => c.digit == "index").unityVertexIndex;
            var fingerBinding=Array.Find(fingers.hands,h=>h.renderer==sourceSkin.name);
            string distal=Array.Find(binding.candidates,c=>c.digit=="index").distalBone;
            var lastIndex=Array.Find(fingerBinding.joints,j=>j.boneName==distal);
            if(lastIndex==null)throw new InvalidOperationException("Original distal index control missing");
            supportRelaxedJoints=Array.FindAll(fingerBinding.joints,j=>j.controlIndex>lastIndex.controlIndex);
            var pads=new List<int>();for(int vertex=0;vertex<dominantBones.Length;vertex++)if(dominantBones[vertex]==dominantBones[indexVertex])pads.Add(vertex);
            supportPadVertices=pads.ToArray();
            supportSurface=new FullInfluenceHandSurface(sourceSkin,originalMesh);
            var indexJoints=Array.FindAll(fingerBinding.joints,j=>j.boneName.StartsWith("finger2-",StringComparison.Ordinal));
            ringOtherJoints=Array.FindAll(fingerBinding.joints,j=>j.boneName.StartsWith("finger3-",StringComparison.Ordinal)||j.boneName.StartsWith("finger4-",StringComparison.Ordinal)||j.boneName.StartsWith("finger5-",StringComparison.Ordinal));
            otherFingerDelta=new Quaternion[ringOtherJoints.Length];
            indexControls=Array.ConvertAll(indexJoints,j=>j.controlIndex);
            var middleJoints=Array.FindAll(ringOtherJoints,j=>j.boneName.StartsWith("finger3-",StringComparison.Ordinal));
            middleControls=Array.ConvertAll(middleJoints,j=>j.controlIndex);middleBaseline=Array.ConvertAll(middleJoints,j=>j.baseline);
            if(indexControls.Length!=3||middleControls.Length!=3)throw new InvalidOperationException("Original index/middle phalanx controls missing");
            // Original skin bone order equals the logical control order (validated by MetricHandPoseInput).
            var indexList=new List<int>();var middleList=new List<int>();var distalList=new List<int>();
            for(int vertex=0;vertex<dominantBones.Length;vertex++){if(Array.IndexOf(indexControls,dominantBones[vertex])>=0)indexList.Add(vertex);int segment=Array.IndexOf(middleControls,dominantBones[vertex]);if(segment>=0)middleList.Add(vertex);if(segment>0)distalList.Add(vertex);}
            indexFingerVertices=indexList.ToArray();middleFingerVertices=middleList.ToArray();middleDistalVertices=distalList.ToArray();
            for(int i=0;i<ringOtherJoints.Length;i++)
            {
                // The same phalanx segment ("-1", "-2", "-3") of the index finger supplies the local flexion delta.
                var name=ringOtherJoints[i].boneName;var segment=name.Substring(name.IndexOf('-'));
                var index=Array.Find(indexJoints,j=>j.boneName.Substring(j.boneName.IndexOf('-'))==segment);
                if(index==null)throw new InvalidOperationException("Original index flexion reference missing for "+name);
                otherFingerDelta[i]=Quaternion.Inverse(index.baseline)*index.reference;
            }
            initialRigPosition = sourceRig.transform.position;
            sourceContact.Pose(Vector3.zero, 0, 0);
            // Register a rigid source frame from the original wrist/MCP proxies. Preserve metre scale.
            var proximal = (sourceRig.SkinBone(2).position - sourceRig.SkinBone(11).position).normalized;
            var lateral = sourceRig.SkinBone(7).position - sourceRig.SkinBone(19).position;
            if (!config.LeftHand)
            {
                var contact = sourceContact.Pose(sourceRig.transform.position - initialRigPosition, config.Tools[4].HoverCurl, config.Tools[4].HoverCurl);
                lateral = contact.ThumbWorldPosition - contact.IndexWorldPosition;
                var web = (sourceRig.SkinBone(3).position + sourceRig.SkinBone(7).position) * .5f;
                var wrist = sourceRig.SkinBone(2).position;
                var back = Vector3.Cross(sourceRig.SkinBone(7).position - wrist, sourceRig.SkinBone(19).position - wrist).normalized;
                float nearest = float.PositiveInfinity;
                for (int vertex = 0; vertex < originalMesh.vertexCount; vertex++)
                {
                    var delta = contact.Surface.WorldPosition(vertex) - web;
                    if (Vector3.Dot(delta, back) >= 0 && delta.sqrMagnitude < nearest)
                    { nearest = delta.sqrMagnitude; webVertex = vertex; }
                }
                if (webVertex < 0) throw new InvalidOperationException("Original dorsal web surface missing.");
                // Palmed-grip witnesses: the most palmar original vertex over the thumb metacarpal (bone 3, thenar eminence)
                // and over the ring (15) and little (19) proximal phalanges. Engineering correspondences, not certified anatomy.
                if (dominantBones[thumbVertex] != 5 || dominantBones[indexVertex] != 9)
                    throw new InvalidOperationException("Mesh bone order no longer matches the original rig bone order.");
                int Palmar(int bone)
                {
                    int best = -1; float most = float.NegativeInfinity;
                    for (int vertex = 0; vertex < dominantBones.Length; vertex++)
                        if (dominantBones[vertex] == bone)
                        { float d = -Vector3.Dot(contact.Surface.WorldPosition(vertex) - wrist, back); if (d > most) { most = d; best = vertex; } }
                    if (best < 0) throw new InvalidOperationException("Original palmar witness missing for bone " + bone);
                    return best;
                }
                thenarVertex = Palmar(3); ringProximalVertex = Palmar(15); littleProximalVertex = Palmar(19);
                int[] Dominated(Predicate<int> bone) { var list = new List<int>(); for (int vertex = 0; vertex < dominantBones.Length; vertex++) if (bone(dominantBones[vertex])) list.Add(vertex); return list.ToArray(); }
                palmedFingerVertices = Dominated(bone => bone >= 11 && bone <= 21 && bone != 14 && bone != 18);
                palmedThumbVertices = Dominated(bone => bone == 4 || bone == 5); thumbPadVertices = Dominated(bone => bone == 5);
                thenarVertices = Dominated(bone => bone == 3); ringProximalVertices = Dominated(bone => bone == 15); littleProximalVertices = Dominated(bone => bone == 19);
            }
            var dorsal = Vector3.Cross(proximal, config.LeftHand ? -lateral : lateral).normalized;
            sourceRig.transform.localRotation = Quaternion.Inverse(Quaternion.LookRotation(proximal, dorsal)) * sourceRig.transform.rotation; bareRotation = sourceRig.transform.localRotation;
            Deform(config.Tools[4].HoverCurl);
            surfaceRenderer = sourceSkin.SurfaceRenderer;
            var originals = surfaceRenderer.sharedMaterials; originalMaterials = originals; sourceMaterials = new Material[originals.Length];
            for (int i = 0; i < originals.Length; i++) { sourceMaterials[i] = Instantiate(originals[i]); owned.Add(sourceMaterials[i]); }
            // Fade clones keep the source maps but render through DCL/GloveFade (see shader note).
            var fadeShader = Shader.Find("DCL/GloveFade");
            if (fadeShader == null) throw new InvalidOperationException("DCL/GloveFade shader missing from build.");
            fadeMaterials = new Material[originals.Length];
            for (int i = 0; i < originals.Length; i++)
            {
                fadeMaterials[i] = FadeMaterial(sourceMaterials[i], fadeShader); config.GloveDetail?.Invoke(fadeMaterials[i]);
                fadeMaterials[i].renderQueue += 2; // it writes depth: after every other clear surface and after the held instrument
            }
            // The forearm is cut short of the elbow. Find that cut end once in the forearm bone frame (the farthest skinned vertex
            // along wrist->forearm) so the glove fades to nothing over the last ForearmFadeRatio of wrist-to-cut instead of showing a cut edge.
            {
                var bone = sourceRig.SkinBone(0); var axis = (Forearm - Wrist).normalized; float cut = float.NegativeInfinity;
                for (int vertex = 0; vertex < sourceSkin.VertexCount; vertex++) cut = Mathf.Max(cut, Vector3.Dot(sourceSkin.WorldVertex(vertex) - Forearm, axis));
                if (!float.IsFinite(cut) || axis == Vector3.zero) throw new InvalidOperationException("Original forearm cut end unavailable.");
                forearmCutLocal = bone.InverseTransformPoint(Forearm + axis * cut); forearmAxisLocal = bone.InverseTransformDirection(axis);
                forearmFadeLength = config.ForearmFadeRatio * (cut + Vector3.Distance(Forearm, Wrist));
            }
            // The source FBX stores alpha zero in an opaque material; initialize opacity explicitly.
            SetOpacity(1);
        }
        private Vector3 forearmCutLocal, forearmAxisLocal; private float forearmFadeLength;
        // World cut point and outward forearm axis for DCL/GloveFade, refreshed after every pose, shift and sway.
        private void UpdateForearmFade()
        {
            if (fadeMaterials == null || forearmFadeLength <= 0 || !initialized) return;
            var bone = sourceRig.SkinBone(0); var cutPoint = bone.TransformPoint(forearmCutLocal); var axis = bone.TransformDirection(forearmAxisLocal).normalized;
            foreach (var material in fadeMaterials) { material.SetVector("_ForearmCut", cutPoint); material.SetVector("_ForearmAxis", axis); material.SetFloat("_ForearmFade", forearmFadeLength); }
        }
        internal float ForearmFadeLengthForTest => forearmFadeLength;
        internal Vector3 ForearmCutForTest => sourceRig.SkinBone(0).TransformPoint(forearmCutLocal);

        public void Select(int toolIndex, bool useClamp = false)
        {
            if (!initialized) throw new InvalidOperationException("Initialize hand before selecting tools.");
            if (selected == toolIndex && clamped == useClamp) return;
            selected = toolIndex; clamped = useClamp;
            current = useClamp ? config.ClampTool : toolIndex >= 0 && toolIndex < config.Tools.Length ? config.Tools[toolIndex] : null;
            instrumentFadeMaterials.Clear(); instrumentRenderers = Array.Empty<Renderer>();
            if (toolVisual != null) { toolVisual.gameObject.SetActive(false); Destroy(toolVisual.gameObject); }
            if (current == null) { Hide(); return; }
            if (current.Scale <= 0) throw new ArgumentException("Tool scale must be positive.");
            toolVisual = Child("Held instrument", poseRoot);
            tipLocal = Vector3.zero; rearLocal = Vector3.zero; ringGrip = false; palmedGrip = false;
            if (string.IsNullOrEmpty(current.Resource) && current.ActiveGrip != GripMode.Pencil)
                throw new InvalidOperationException("Hand-only tool " + toolIndex + " declares a " + current.ActiveGrip + " grip.");
            if (!string.IsNullOrEmpty(current.Resource))
            {
                var source = Resources.Load<GameObject>(current.Resource);
                if (source == null) throw new InvalidOperationException("Missing operative tool: " + current.Resource);
                var instance = Instantiate(source, toolVisual, false);
                instance.transform.localScale *= current.Scale;
                // The scalpel is modelled lying on its side: the cutting edge along -x. A quarter turn about the shaft brings the edge down to the skin,
                // so the blade stands on its edge. CloseOnHandle then brings thumb and index onto the flat faces.
                if (current.Resource == "ProcedureTools/scalpel") instance.transform.localRotation = Quaternion.AngleAxis(90, Vector3.forward) * instance.transform.localRotation;
                var marker = Find(instance.transform, "WorkingTip");
                if (marker == null) throw new InvalidOperationException("Operative tool has no WorkingTip: " + current.Resource);
                RestoreMarker(marker);
                tipLocal = poseRoot.InverseTransformPoint(marker.position);
                // Empty FBX locators were flattened to the origin; recover only that broken import.
                if (tipLocal == Vector3.zero) tipLocal = current.TipAnchor;
                if (tipLocal == Vector3.zero) throw new InvalidOperationException("Authored working tip collapsed to tool origin: " + current.Resource);
                // The imported mesh, including its authored transform, supplies the rear support.
                // No normalized hand/tool scale or guessed handle length.
                float rear = float.NegativeInfinity;
                foreach (var filter in instance.GetComponentsInChildren<MeshFilter>(true))
                    if (filter.sharedMesh != null)
                        for (int corner = 0; corner < 8; corner++)
                        {
                            var bounds = filter.sharedMesh.bounds;
                            var offset = Vector3.Scale(bounds.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                            rear = Mathf.Max(rear, poseRoot.InverseTransformPoint(filter.transform.TransformPoint(bounds.center + offset)).z);
                        }
                if (!float.IsFinite(rear) || rear <= tipLocal.z) throw new InvalidOperationException("Invalid authored handle extent: " + current.Resource);
                rearLocal = new Vector3(0, 0, rear);
                // Authored finger rings (renderer bounds need no CPU-readable mesh) switch to a ring grip.
                var rings = Array.FindAll(instance.GetComponentsInChildren<Renderer>(true), r => r.name.StartsWith("FingerRing", StringComparison.Ordinal));
                bool hasRings = false;
                if (rings.Length == 2)
                {
                    ringLocalA = poseRoot.InverseTransformPoint(rings[0].bounds.center);
                    ringLocalB = poseRoot.InverseTransformPoint(rings[1].bounds.center);
                    hasRings = ringLocalA != ringLocalB;
                }
                // The declared grip must agree with the authored instrument; no silent switch between grips.
                if ((current.ActiveGrip != GripMode.Pencil) != hasRings)
                    throw new InvalidOperationException("Declared " + current.ActiveGrip + " grip does not match the authored finger rings (" + rings.Length + "): " + current.Resource);
                ringGrip = current.ActiveGrip == GripMode.Ring;
                palmedGrip = current.ActiveGrip == GripMode.Palmed;
                instrumentProxies.Clear();
                if (ringGrip || palmedGrip) CollectInstrumentProxies(instance.transform, rings);
                if (palmedGrip) MeasurePalmedInstrument();
                foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
                {
                    var name = renderer.name.ToLowerInvariant();
                    // Authored insulation (cautery housing/buttons/cable, sealer jaws/housing) keeps its generator colour as plastic.
                    var authored = renderer.sharedMaterial;
                    if (authored != null && (authored.name.StartsWith("HF_Cautery", StringComparison.Ordinal) || authored.name.StartsWith("HF_Sealer", StringComparison.Ordinal)))
                    { renderer.sharedMaterial = Material(authored.color, config.GloveSmoothness, config.NonMetallic); continue; }
                    var color = name.Contains("gold") || name.Contains("carbide") ? config.GoldColor : name.Contains("grip") || name.Contains("mount") || name.StartsWith("ratchet", StringComparison.Ordinal) ? config.DarkSteelColor : config.SteelColor;
                    renderer.sharedMaterial = name.StartsWith("boxlockseam", StringComparison.Ordinal) ? Material(Color.Lerp(Color.black, config.SteelColor, config.SeamShade), 0, 0) : Material(color, config.SteelSmoothness * (name.StartsWith("ratchet", StringComparison.Ordinal) ? config.RatchetGloss : 1), config.SteelMetallic);
                }
            }
            poseRoot.gameObject.SetActive(true);
            ringFingersSolved = false;
            if (ringGrip && !LeftHand) SelectRing();
            if (palmedGrip && LeftHand) throw new InvalidOperationException("Palmed grip is defined for the right working hand only.");
            palmedAimed = false;
            if (palmedGrip) SelectPalmed();
            grip.localPosition = current.GripAnchor;
            BuildAttachment(current.Attachment);
            instrumentRenderers = toolVisual.GetComponentsInChildren<Renderer>(true);
            handleTriangles = null;
            foreach (var renderer in instrumentRenderers)
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    // Cotton and cloth keep the shader that lets light through them; the glove's shader has no such light (N1010).
                    if (current.Attachment != Attachment.Cloth && current.Attachment != Attachment.Swab && current.Attachment != Attachment.PovidoneSwab)
                        materials[i] = FadeMaterial(materials[i], fadeMaterials[0].shader);
                    materials[i].SetFloat("_KeepWorkingEnd", 1);
                    if (current.Attachment != Attachment.Gauze && current.Attachment != Attachment.Cloth && current.Attachment != Attachment.Swab && current.Attachment != Attachment.PovidoneSwab)
                    { materials[i].SetFloat("_MarkTest", (float)UnityEngine.Rendering.CompareFunction.Always); materials[i].SetFloat("_MarkWrite", (float)UnityEngine.Rendering.StencilOp.Replace); }
                    // The glove leaves out the pixels of the instrument, so it does not wash the steel out to sky blue (user 2026-12-02).
                    // A gauze lies under the fingertips that press it: not marked, the glove covers it.
                    materials[i].renderQueue = fadeMaterials[0].renderQueue - 1;
                    instrumentFadeMaterials.Add(materials[i]);
                }
                renderer.sharedMaterials = materials;
            }
            // Hide only verified authored marks; never guess a selector for renamed or combined imports.
            if (toolIndex == 4 && !useClamp && !LeftHand && current.Resource == "ProcedureTools/scalpel")
            {
                var diagnosticArgs = Environment.GetCommandLineArgs();
                bool witness = Array.IndexOf(diagnosticArgs, "-surgeryScalpelGripWitness") >= 0;
                bool diagnostic = witness || Array.IndexOf(diagnosticArgs, "-surgeryScalpelGripDiagnostic") >= 0;
                var expected = new HashSet<string>(StringComparer.Ordinal);
                for (int index = 1; index <= 11; index++) expected.Add("No3GripMark_" + index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture));
                var protectedParts = new HashSet<string>(new[] { "No3ScalpelHandle", "No3GripPanel", "BladeMountShoulder", "No10Blade" }, StringComparer.Ordinal);
                var candidates = new List<Renderer>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                bool separate = true;
                foreach (var renderer in instrumentRenderers)
                {
                    var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                    if (renderer is MeshRenderer && mesh != null) protectedParts.Remove(renderer.name);
                    if (!expected.Contains(renderer.name)) continue;
                    candidates.Add(renderer); seen.Add(renderer.name);
                    separate &= renderer is MeshRenderer && mesh != null && mesh.subMeshCount == 1;
                }
                bool ready = separate && candidates.Count == expected.Count && seen.Count == expected.Count && protectedParts.Count == 0;
                foreach (var renderer in instrumentRenderers)
                {
                    bool before = renderer.enabled;
                    if (ready && candidates.Contains(renderer)) renderer.enabled = false;
                    if (!diagnostic) continue;
                    var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
                    string path = renderer.name;
                    for (var node = renderer.transform.parent; node != null && node != toolVisual; node = node.parent) path = node.name + "/" + path;
                    var names = Array.ConvertAll(renderer.sharedMaterials, material => material == null ? "(null)" : material.name + "/" + (material.shader == null ? "(null)" : material.shader.name));
                    Debug.Log("DCL_SCALPEL_GRIP path=" + Uri.EscapeDataString(path) + " name=" + Uri.EscapeDataString(renderer.name)
                        + " mesh=" + Uri.EscapeDataString(mesh == null ? "(none)" : mesh.name)
                        + " submeshes=" + (mesh == null ? "none" : mesh.subMeshCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
                        + " materials=" + Uri.EscapeDataString(string.Join(";", names)) + " before=" + before + " after=" + renderer.enabled);
                }
                string status = "DCL_SCALPEL_GRIP " + (ready ? "READY" : "BLOCKED") + " witness=" + witness + " matched=" + candidates.Count + " distinct=" + seen.Count + " missingProtected=" + protectedParts.Count;
                if (!ready) Debug.LogWarning(status + " no renderer hidden; missing, duplicate or combined part metadata");
                else if (diagnostic) Debug.Log(status);
            }
            curl = !LeftHand && !string.IsNullOrEmpty(current.Resource) ? current.ContactCurl : current.HoverCurl;
            Deform(curl);
            posed = false;
            // Keep hidden until the first valid world pose; never flash at the origin on selection.
            Hide();
        }

        public void UpdatePose(Vector3 contactPoint, Vector3 surfaceNormal, Vector3 towardsSurgeon,
            bool pressed, bool pointerOverUI, float deltaTime)
        {
            if (!initialized || current == null) return;
            RestoreSway();
            if (pointerOverUI) { Hide(); return; }
            if(supportPoseUsed&&!supportContact)posed=false;
            poseRoot.gameObject.SetActive(true);
            var normal = surfaceNormal.normalized;
            var toward = Vector3.ProjectOnPlane(towardsSurgeon, normal).normalized;
            if (normal == Vector3.zero || toward == Vector3.zero) { Hide(); return; }
            toward = Quaternion.AngleAxis(config.ApproachYawDegrees, normal) * toward;
            var pitch = ((selected==7?config.ScissorsApproachDegrees:config.ApproachDegrees) + (pressed && !LeftHand ? config.ContactPitchDegrees : 0)) * Mathf.Deg2Rad;
            pitch = Mathf.Max(pitch, LeastPitch);
            var shaft = toward * Mathf.Cos(pitch) + normal * Mathf.Sin(pitch);
            var rotation = Quaternion.LookRotation(shaft, normal);
            // Hand tie (tool 6): both hands pinch the thread while pulling and relax between pulls; otherwise only the working hand closes on press.
            var targetCurl = supportContact||(!LeftHand||selected==6) && (!string.IsNullOrEmpty(current.Resource) || pressed) ? current.ContactCurl : current.HoverCurl;
            // ponytail: the CPU-skinned pose costs 12 ms (operative) / 7.5 ms (support) per frame; repeat inputs with a settled curl reuse the last pose.
            // Skin-height support (a hand resting on moving skin) is cached only when the caller names the surface state (projection and its change revision): the surface can move under unchanged inputs.
            var key=(contactPoint,normal,toward,pressed,selected,supportContact,supportThread,(object)current,config.SurgeonView!=null?config.SurgeonView.position:Vector3.zero,supportSurfaceState,LeastPitch);
            if(posed&&poseCacheValid&&(supportHeight==null||supportSurfaceState!=null)&&key.Equals(poseCacheKey)&&Mathf.Abs(curl-targetCurl)<1e-4f){poseRoot.gameObject.SetActive(true);SetOpacity(Alpha(pressed));return;}
            poseCacheValid=false;
            var target = contactPoint + normal * (supportContact||pressed && !LeftHand ? 0 : config.HoverLift);
            poseRoot.SetPositionAndRotation(target - rotation * tipLocal, rotation);
            var blend = 1 - Mathf.Exp(-config.PoseResponse * Mathf.Max(0, deltaTime));
            curl = posed ? Mathf.Lerp(curl, targetCurl, blend) : targetCurl;
            surgeonDirection = supportContact || config.SurgeonView == null ? Vector3.ProjectOnPlane(towardsSurgeon, normal) : Vector3.ProjectOnPlane(config.SurgeonView.position - target, normal);
            surfaceOrigin = contactPoint; surfaceNormalForPose = normal;
            Deform(curl);
            if(supportContact&&!supportThread&&supportHeight!=null)
            {
                var toWorld=sourceSkin.LocalToWorld;
                if(supportPoints==null||supportPoints.Length!=handVertices.Length)supportPoints=new Vector3[handVertices.Length];
                for(int i=0;i<handVertices.Length;i++)supportPoints[i]=toWorld.MultiplyPoint3x4(sourceSkin.LocalVertex(handVertices[i]));
                float lift=supportHeightAbove!=null?SupportLift(out int lifted):SupportLiftFromHeights(out lifted);
                if(ComparePoseForTest)
                {
                    float full=SupportLiftFromHeights(out int expected);if(lift!=full||lifted!=expected)throw new InvalidOperationException($"Support hand lift differs from the search with every skin height: {lift:R} at {lifted}, {full:R} at {expected}");
                    if(lift>0)LiftsComparedForTest++;
                }
                if(lifted>=0)supportVertex=handVertices[lifted];
                poseRoot.position+=Vector3.up*lift;
            }
            if (LeftHand) SurfaceClearance = MinimumGloveDistance(contactPoint, normal, sourceSkin.LocalToWorld); else { clearanceFrame = sourceSkin.LocalToWorld; clearanceDue = true; }
            // The fixed support hand retains its clearance lift. Never displace the operative WorkingTip.
            // The pencil frame and surgeon-side roll place the working hand around the anchored instrument.
            if (LeftHand && !supportContact && SurfaceClearance < config.MinimumClearance)
            {
                poseRoot.position += normal * (config.MinimumClearance - SurfaceClearance);
                SurfaceClearance = config.MinimumClearance;
            }
            SetOpacity(Alpha(pressed));
            posed = true;poseCacheKey=key;poseCacheValid=true;swayOnSupport=supportContact;
            poseRoot.gameObject.SetActive(true);
        }

        // The least lift that brings every hand vertex to the skin or above it, and the first vertex that needs it (-1: none).
        private float SupportLiftFromHeights(out int first)
        {
            float lift=0;first=-1;
            for(int i=0;i<supportPoints.Length;i++){var point=supportPoints[i];float height=supportHeight(point.x,point.z);if(float.IsFinite(height)&&height-point.y>lift){lift=height-point.y;first=i;}}
            return lift;
        }
        // The same lift from fewer triangles: only skin higher than the lift found so far is looked up, and every 16th vertex goes first to find most of it.
        private float SupportLift(out int first)
        {
            float lift=0;first=-1;const float slack=1e-6f; // metres, above the rounding of a height; the exact comparison follows
            bool Raises(int i){var point=supportPoints[i];float height=supportHeightAbove(point.x,point.z,point.y+lift-slack);if(!(float.IsFinite(height)&&height-point.y>lift))return false;lift=height-point.y;return true;}
            for(int i=0;i<supportPoints.Length;i+=16)Raises(i);
            // One step below, so that the first vertex that needs this lift is found again.
            if(lift>0)lift=BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(lift)-1);
            for(int i=0;i<supportPoints.Length;i++)if(Raises(i))first=i;
            return lift;
        }
        public void UpdateSupportPose(Vector3 point,Vector3 normal,Vector3 toward,bool pressed,bool thread=false,Func<float,float,float> skinHeight=null,object surfaceState=null,Func<float,float,float,float> skinHeightAbove=null)
        {
            supportThread=thread;supportHeight=skinHeight;supportSurfaceState=surfaceState;supportHeightAbove=skinHeightAbove;
            if(!LeftHand)throw new InvalidOperationException("Support contact requires the original left hand");
            if(!supportPoseUsed){supportRestRotation=sourceRig.transform.localRotation;supportPoseUsed=true;}
            supportTarget=point;supportContact=true;
            try{UpdatePose(point,normal,toward,pressed,false,Time.unscaledDeltaTime);}
            finally{supportContact=false;}
        }
        // drive: 0 at needle contact .. 1 when the needle tip is out; sweepSign: direction the needle turns about planeNormal while driving.
        public void UpdateNeedlePose(Vector3 grasp,Vector3 tangent,Vector3 planeNormal,Vector3 toward,bool pressed,float drive=float.NaN,float sweepSign=1)
        {
            // Keep the authored holder jaw at the same rigid needle grasp point while the wrist turns.
            if(!float.IsFinite(drive))
            {
                // No drive progress (free suturing, audits): keep the forearm on the surgeon side with a bounded tilt toward the needle curve.
                var curveNormal=Vector3.Cross(tangent,planeNormal).normalized;
                var normal=(Vector3.up+Vector3.ProjectOnPlane(curveNormal,Vector3.up)*config.NeedleWristFollow).normalized;
                UpdatePose(grasp,normal,toward-grasp,pressed,false,Time.unscaledDeltaTime);
            }
            else
            {
                // Rigid grip (user decision 2026-11-10, same model a tracked VR controller will drive): the holder lies along the needle-plane normal,
                // i.e. along the incision, on the surgeon's right, and the forearm rolls about its shaft from pronated (-range/2) at contact to
                // supinated (+range/2) when the tip is out, turning with the needle. Mouse-only presentation; a VR controller supplies the real roll.
                var axis=planeNormal.normalized;float roll=Mathf.Sign(sweepSign)*Mathf.Lerp(-config.NeedleWristRollRange/2,config.NeedleWristRollRange/2,Mathf.Clamp01(drive));
                var surgeonRight=Vector3.Cross(Vector3.up,grasp-toward);surgeonRight.y=0;surgeonRight=surgeonRight.sqrMagnitude>0?surgeonRight.normalized:Vector3.right;
                var shaft=Vector3.Dot(axis,surgeonRight)>=0?axis:-axis;
                UpdatePose(grasp,Quaternion.AngleAxis(shaft==axis?roll:-roll,shaft)*Vector3.up,shaft,pressed,false,Time.unscaledDeltaTime);
            }
            if(initialized&&current!=null){poseRoot.position+=grasp-WorkingTip;LiftAboveSurface(grasp);SetOpacity(Alpha(pressed));}
        }
        // Patient skin height and its upper bound over an xz box (SurgeryWorld); null leaves the needle hand where the rigid grip puts it.
        public Func<float,float,float> NeedleSurface;public Func<float,float,float,float> NeedleSurfaceAbove;public Func<float,float,float,float,float> NeedleSurfaceMax;
        internal float LastLiftDegrees;private Vector3[] liftVertices;private readonly List<Vector3> liftCandidates=new List<Vector3>();
        // The rigid grip can put the fingers wrapped under the handle below the skin at needle contact (bites across the incision lay
        // the holder along it, low). Pitch the hand up about the needle grasp, the least angle that clears the skin, so the jaw stays on the needle.
        private void LiftAboveSurface(Vector3 pivot)
        {
            if(NeedleSurface==null)return;
            var back=Vector3.ProjectOnPlane(Wrist-pivot,Vector3.up);if(back.sqrMagnitude==0)return;back.Normalize();
            var axis=Vector3.Cross(Vector3.up,back);if((Quaternion.AngleAxis(1,axis)*(Wrist-pivot)).y<(Wrist-pivot).y)axis=-axis;
            if(liftVertices==null||liftVertices.Length!=sourceSkin.VertexCount)liftVertices=new Vector3[sourceSkin.VertexCount];
            sourceSkin.CopyWorldVertices(liftVertices);LastLiftDegrees=LiftDegrees(pivot,axis,back,false);
            if(ComparePoseForTest&&LastLiftDegrees>0)NeedleLiftsComparedForTest++;
            if(ComparePoseForTest&&LastLiftDegrees!=LiftDegrees(pivot,axis,back,true))throw new InvalidOperationException("Needle hand lift differs from the search with every skin height");
            if(LastLiftDegrees>0)poseRoot.RotateAround(pivot,axis,LastLiftDegrees);
        }
        // everyHeight: look up the skin height under every tested vertex. Otherwise only whether the skin is above the vertex, which leaves out
        // the triangles below it, and the search stops at the first vertex that is under the skin.
        private float LiftDegrees(Vector3 pivot,Vector3 axis,Vector3 back,bool everyHeight)
        {
            // Every point is a question of its own and the skin is only read, so the points are shared out over the processor cores.
            bool Clears(float degrees,List<Vector3> points)
            {
                var turn=Quaternion.AngleAxis(degrees,axis);
                if(everyHeight)
                {
                    foreach(var p in points){var q=pivot+turn*(p-pivot);float h=NeedleSurface(q.x,q.z);if(float.IsFinite(h)&&q.y-h<0)return false;}
                    return true;
                }
                int count=points.Count;bool under=false;
                System.Threading.Tasks.Parallel.For(0,RollParts,part=>
                {
                    for(int i=(int)((long)count*part/RollParts),end=(int)((long)count*(part+1)/RollParts);i<end&&!System.Threading.Volatile.Read(ref under);i++)
                    {var q=pivot+turn*(points[i]-pivot);if(NeedleSurfaceAbove(q.x,q.z,q.y)>q.y)System.Threading.Volatile.Write(ref under,true);}
                });
                return !under;
            }
            float minX=float.PositiveInfinity,maxX=float.NegativeInfinity,minZ=float.PositiveInfinity,maxZ=float.NegativeInfinity;
            foreach(var p in liftVertices){if(p.x<minX)minX=p.x;if(p.x>maxX)maxX=p.x;if(p.z<minZ)minZ=p.z;if(p.z>maxZ)maxZ=p.z;}
            float ceiling=NeedleSurfaceMax!=null?NeedleSurfaceMax(minX,maxX,minZ,maxZ):float.PositiveInfinity;
            // Pitching up lowers only what lies ahead of the grasp; those and everything not surely above the skin are tested.
            liftCandidates.Clear();foreach(var p in liftVertices)if(p.y<ceiling||Vector3.Dot(p-pivot,back)<0)liftCandidates.Add(p);
            if(Clears(0,liftCandidates))return 0;
            // ponytail: bisection up to 90 deg (handle upright) in 12 steps (~0.02 deg). A contact pitch cannot clear (e.g. at the grasp itself) is left alone.
            float lo=0,hi=90;if(!Clears(hi,liftCandidates))return 0;
            for(int i=0;i<12;i++){float mid=(lo+hi)*.5f;if(Clears(mid,liftCandidates))hi=mid;else lo=mid;}
            return hi;
        }
        public void UpdateThreadPose(Vector3 point,Vector3 toward,bool pressed)
        {
            UpdatePose(point,Vector3.up,toward-point,pressed,false,Time.unscaledDeltaTime);
            // A held thread stays in the authored jaw even when the pointer changes to hover.
            if(initialized&&current!=null){poseRoot.position+=point-WorkingTip;UpdateForearmFade();}
        }

        internal void SetRetainedOpacity(bool pressed){if(!LeftHand||!initialized||poseRoot==null||!poseRoot.gameObject.activeInHierarchy)throw new InvalidOperationException("Retained support hand unavailable");SetOpacity(Alpha(pressed));}
        // Knot/Cut (hand tie, cutting the held tail): both hands stay a little more visible than the ordinary pressed fade (user 2026-11-28).
        public bool Tying;
        // Tying changes after the operative hand was posed this frame (PoseSupportHand); re-apply its fade without re-posing.
        internal void RefreshFade(bool pressed){if(initialized&&poseRoot!=null&&poseRoot.gameObject.activeSelf)SetOpacity(Alpha(pressed));}
        float Alpha(bool pressed)=>Tying?config.TyingAlpha:pressed?config.PressedAlpha:config.HoverAlpha;
        internal bool Shown => poseRoot != null && poseRoot.gameObject.activeInHierarchy;
        public void Hide() { if (poseRoot != null) poseRoot.gameObject.SetActive(false); SetOpacity(1); poseCacheValid = false; Tying = false; }

        public bool Transparent => opacity < 1;
        internal bool InstrumentOpaque => instrumentFadeMaterials.Count > 0 && instrumentFadeMaterials.TrueForAll(m => m.color.a >= 1 && m.renderQueue < fadeMaterials[0].renderQueue && m.GetFloat("_MarkWrite") > 0);
        private void SetOpacity(float alpha)
        {
            // Instruments stay opaque while the glove fades (user 2026-12-02 "반투명하지 않게"): a faded steel handle
            // showed the blue drape through it and read as sky blue.
            foreach (var material in instrumentFadeMaterials)
            {
                var color = material.color; color.a = 1; material.color = color;
                material.SetVector("_WorkingTip", WorkingTip);
                material.SetVector("_GripPosition", GripPosition);
            }
            foreach (var renderer in instrumentRenderers) renderer.shadowCastingMode = ShadowCastingMode.On;
            UpdateForearmFade();
            if (sourceMaterials == null || opacity == alpha) return;
            opacity = alpha;
            if (alpha >= 1)
            {
                foreach (var material in sourceMaterials) { var color = material.color; color.a = 1; material.color = color; }
                surfaceRenderer.sharedMaterials = sourceMaterials;
            }
            else
            {
                for (int i = 0; i < fadeMaterials.Length; i++) { var color = sourceMaterials[i].color; color.a = alpha; fadeMaterials[i].color = color; }
                surfaceRenderer.sharedMaterials = fadeMaterials;
            }
            surfaceRenderer.shadowCastingMode = alpha >= 1 ? ShadowCastingMode.On : ShadowCastingMode.Off;
        }

        private Material FadeMaterial(Material source, Shader shader)
        {
            var fade = new Material(shader); fade.color = source.color;
            fade.mainTexture = source.mainTexture; fade.mainTextureScale = source.mainTextureScale; fade.mainTextureOffset = source.mainTextureOffset;
            if (source.HasProperty("_BumpMap")) fade.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
            if (source.HasProperty("_Glossiness")) fade.SetFloat("_Glossiness", source.GetFloat("_Glossiness"));
            else if (source.HasProperty("_Smoothness")) fade.SetFloat("_Glossiness", source.GetFloat("_Smoothness")); // URP-imported FBX material
            if (source.HasProperty("_Metallic")) fade.SetFloat("_Metallic", source.GetFloat("_Metallic"));
            if (source.HasProperty("_DetailSize")) { fade.SetTexture("_Detail", source.GetTexture("_Detail")); fade.SetVector("_DetailSize", source.GetVector("_DetailSize")); fade.SetVector("_DetailForm", source.GetVector("_DetailForm")); }
            owned.Add(fade); return fade;
        }

        public void VerifySourcePair(OperativeToolHand right)
        {
            if (!LeftHand || right.LeftHand || sourceSkin == right.sourceSkin || originalMesh == right.originalMesh)
                throw new InvalidOperationException("Original handtie pair must have independent left and right source skins.");
            foreach (var hand in new[] { this, right })
            {
                if (hand.sourceRig.BoneCount != 22 || hand.originalMesh.vertexCount != 30843 || hand.sourceRig.transform.lossyScale != Vector3.one)
                    throw new InvalidOperationException("Original handtie rig, topology or metre scale changed.");
                foreach (var material in hand.surfaceRenderer.sharedMaterials)
                    if (material == null || Array.IndexOf(hand.originalMaterials, material) >= 0 || (Array.IndexOf(hand.sourceMaterials, material) < 0 && Array.IndexOf(hand.fadeMaterials, material) < 0))
                        throw new InvalidOperationException("Original hand material must stay separate from the fading runtime clone.");
                using (var counts = hand.originalMesh.GetBonesPerVertex())
                {
                    int maximum = 0, overFour = 0;
                    foreach (var count in counts) { maximum = Mathf.Max(maximum, count); if (count > 4) overFour++; }
                    if (maximum != 9 || overFour != 3063) throw new InvalidOperationException("Original full-influence skin weights lost.");
                }
                hand.poseRoot.gameObject.SetActive(true);
                var before = hand.sourceContact.Pose(hand.sourceRig.transform.position - hand.initialRigPosition, 0, 0);
                var after = hand.sourceContact.Pose(hand.sourceRig.transform.position - hand.initialRigPosition, 1, 1);
                if (before.ThumbWorldPosition == after.ThumbWorldPosition || before.IndexWorldPosition == after.IndexWorldPosition)
                    throw new InvalidOperationException("Original thumb/finger controls did not move rendered skin.");
                hand.poseRoot.gameObject.SetActive(false);
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-surgerySelfTest") >= 0) right.VerifyPencilGrip();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-surgeryNeedleHandCheck") >= 0) right.VerifyNeedleGrip();
        }

        private void VerifyNeedleGrip()
        {
            Select(8);float tolerance=SurgeryProfile.Load().Get("needle.float_tolerance","m"),maximum=0;int checks=0;
            foreach(var tangent in new[]{Vector3.right,Vector3.up,Vector3.left,Vector3.down})foreach(bool pressed in new[]{false,true})
            {
                UpdateNeedlePose(Vector3.zero,tangent,Vector3.forward,Vector3.forward+Vector3.up,pressed);
                float error=Vector3.Distance(WorkingTip,Vector3.zero);maximum=Mathf.Max(maximum,error);
                if(error>tolerance||poseRoot.up.y<=0||opacity!=Alpha(pressed))throw new InvalidOperationException("Needle jaw anchor/upright wrist/fade mismatch");
                checks++;
            }
            Hide();Debug.Log("DCL_NEEDLE_HAND_CHECK PASS poses="+checks+" maximum-jaw-error-m="+maximum.ToString("R")+" original-hand-assets=true clinicalValidation=false");
        }

        private void VerifyPencilGrip()
        {
            int checks = 0, ringChecks = 0; float minimum = float.PositiveInfinity, worstRing = 0, worstIndex = 0, worstMiddle = 0, worstPenetration = 0;
            foreach (int tool in new[] { 2, 4, 5, 7, 8, 9 })
                foreach (bool clamp in tool == 5 ? new[] { false, true } : new[] { false })
                {
                    Select(tool, clamp);
                    foreach (bool pressed in new[] { false, true })
                        foreach (float yaw in new[] { config.ApproachYawDegrees, -config.ApproachYawDegrees })
                        {
                            UpdatePose(Vector3.zero, Vector3.up, Quaternion.AngleAxis(yaw, Vector3.up) * Vector3.forward, pressed, false, 1 / config.PoseResponse);
                            Vector3 Point(int vertex) => sourceSkin.WorldVertex(vertex);
                            if (ringGrip)
                            {
                                var middle = (poseRoot.TransformPoint(ringLocalA) + poseRoot.TransformPoint(ringLocalB)) * .5f;
                                if (Vector3.Distance((sourceRig.SkinBone(5).position + sourceRig.SkinBone(17).position) * .5f, middle) > 1e-4f || RingInsertionOffset > config.MaximumRingOffset)
                                    throw new InvalidOperationException("Thumb/ring finger not registered in the finger rings: " + current.Resource + " offset=" + RingInsertionOffset.ToString("R"));
                                MeasureRingFingers();
                                float tolerance = config.RingContactTolerance;
                                if (Mathf.Abs(RingIndexGap) > tolerance || Mathf.Abs(RingMiddleGap) > tolerance || RingFingerPenetration > tolerance)
                                    throw new InvalidOperationException("Index shank rest / middle ring support / instrument clearance outside tolerance: " + current.Resource + " index-gap=" + RingIndexGap.ToString("R") + " middle-gap=" + RingMiddleGap.ToString("R") + " penetration=" + RingFingerPenetration.ToString("R"));
                                ringChecks++; worstRing = Mathf.Max(worstRing, RingInsertionOffset);
                                worstIndex = Mathf.Max(worstIndex, Mathf.Abs(RingIndexGap)); worstMiddle = Mathf.Max(worstMiddle, Mathf.Abs(RingMiddleGap)); worstPenetration = Mathf.Max(worstPenetration, RingFingerPenetration);
                            }
                            else
                            {
                                var support = poseRoot.TransformPoint(rearLocal);
                                var pinch = (Point(thumbVertex) + Point(indexVertex)) * .5f;
                                if (tool == 4)
                                {
                                    // Thumb and index rest on the flat faces of the scalpel handle; the index turn moves the web a little off the rear end.
                                    float thumb = HandleGap(thumbPadVertices), index = HandleGap(supportPadVertices);
                                    if (Mathf.Abs(thumb) > 3e-4f || Mathf.Abs(index) > 3e-4f || Vector3.Distance(Point(webVertex), support) > 1e-3f)
                                        throw new InvalidOperationException("Thumb/index not resting on the scalpel handle: " + HandleGapReport());
                                }
                                else if (string.IsNullOrEmpty(current.Resource))
                                {
                                    // Cotton: nothing lies in the web of the hand; thumb and index pads meet at the declared grip inside it.
                                    if (Vector3.Distance(pinch, grip.position) > 1e-4f) throw new InvalidOperationException("Thumb and index are not at the held cotton: " + Vector3.Distance(pinch, grip.position).ToString("R"));
                                }
                                else if (Point(webVertex) != support || Vector3.ProjectOnPlane(pinch - support, poseRoot.forward) != Vector3.zero)
                                    throw new InvalidOperationException("Original pencil witnesses detached from instrument: " + current.Resource);
                            }
                            if (WorkingTip != Vector3.up * (pressed ? 0 : config.HoverLift))
                                throw new InvalidOperationException("Operative tip lifted away from cursor: " + current.Resource);
                            if (sourceRig.transform.lossyScale != Vector3.one || opacity != Alpha(pressed))
                                throw new InvalidOperationException("Pencil registration changed source scale or fade.");
                            if (SurfaceClearance <= 0) throw new InvalidOperationException("Hand crosses operative tangent plane: tool " + tool + " " + current.Resource + " " + SurfaceClearance.ToString("R"));
                            minimum = Mathf.Min(minimum, SurfaceClearance); checks++;
                        }
                    if (ringGrip) VerifyRingReuse(tool, clamp);
                }
            Select(12); VerifyRingReuse(12, false); // the vessel sealer, whose poses are not measured above
            Hide();
            VerifyPalmedGrip(8);
            Debug.Log("DCL_HAND_GRIP_SELF_TEST PASS tools=7 poses=" + checks + " ring-poses=" + ringChecks + " original-web,shaft-registration,ring-registration,anchored-tip,unit-scale,hover-pressed-fade hand-clearance-m=" + minimum.ToString("R") + " ring-offset-m=" + worstRing.ToString("R")
                + " index-shank-gap-m=" + worstIndex.ToString("R") + " middle-ring-gap-m=" + worstMiddle.ToString("R") + " finger-penetration-m=" + worstPenetration.ToString("R") + " clinicalValidation=false");
        }

        private void Deform(float amount)
        {
            if(supportPoseUsed&&!supportContact){sourceRig.transform.localRotation=supportRestRotation;supportPoseUsed=false;}
            if (FingerCotton) sourceRig.transform.localRotation = bareRotation; // a pencil grip leaves its own turn behind
            // Reuse the handtie input/CPU skin seam; no Gaussian bending, new mesh or right-hand mirror.
            // The ring pose sets the same thumb/index controls and rig position itself, so skip the discarded pencil capture.
            bool ringPose = !supportContact && !LeftHand && current != null && !string.IsNullOrEmpty(current.Resource) && ringGrip;
            bool palmedPose = !supportContact && !LeftHand && current != null && !string.IsNullOrEmpty(current.Resource) && palmedGrip;
            var frame = ringPose || palmedPose ? null : sourceContact.Pose(sourceRig.transform.position - initialRigPosition, amount, amount);
            if(supportContact)
            {
                // The other fingers stay relaxed (open) so they do not curl into the skin. Holding a thread tail also turns the thumb
                // about its root (the ring grip's opposition) until its pad meets the index pad, solved once and reused (H42 open item).
                foreach(var joint in supportRelaxedJoints)sourceRig.Control(joint.controlIndex).localRotation=joint.baseline;
                if(supportThread){if(!threadPinchSolved)SolveThreadPinch(amount);float blend=Mathf.Clamp01(amount);if(threadPinchThumbAmount<1){sourceContact.Pose(sourceRig.transform.position-initialRigPosition,blend*threadPinchThumbAmount,blend);foreach(var joint in supportRelaxedJoints)sourceRig.Control(joint.controlIndex).localRotation=joint.baseline;}var thumbRoot=sourceRig.Control(3);thumbRoot.localRotation=Quaternion.Slerp(thumbRoot.localRotation,threadPinchThumb,blend);sourceRig.Evaluate();}
                frame=new MetricHandContactFrame(supportSurface.CaptureAfterInput(),thumbVertex,indexVertex);
                var wrist=sourceRig.SkinBone(2).position;
                var forward=(sourceRig.SkinBone(7).position+sourceRig.SkinBone(19).position)*.5f-wrist;
                // Original left-hand chirality: the dorsal side faces away from the supported skin.
                var normal=Vector3.Cross(sourceRig.SkinBone(19).position-wrist,sourceRig.SkinBone(7).position-wrist);
                if(forward==Vector3.zero||normal==Vector3.zero)throw new InvalidOperationException("Original support contact frame collapsed");
                // Pitch the anchored support wrist toward the surgeon, as for the operative hand.
                var pitch=config.ApproachDegrees*Mathf.Deg2Rad;
                var approach=-surgeonDirection.normalized*Mathf.Cos(pitch)-surfaceNormalForPose*Mathf.Sin(pitch);
                var rotation=Quaternion.LookRotation(approach,surfaceNormalForPose)*Quaternion.Inverse(Quaternion.LookRotation(forward,normal));
                var position=sourceRig.transform.position;sourceRig.transform.rotation=rotation*sourceRig.transform.rotation;
                var contact=frame.PinchCenter;supportVertex=-1;
                if(!supportThread)
                {
                    // Register the underside of the original distal index, rather than its pencil-grip mark.
                    float lowest=float.PositiveInfinity;
                    foreach(int vertex in supportPadVertices)
                    {
                        float height=Vector3.Dot(rotation*(frame.Surface.WorldPosition(vertex)-frame.IndexWorldPosition),surfaceNormalForPose);
                        if(height<lowest){lowest=height;supportVertex=vertex;}
                    }
                    if(supportVertex<0)throw new InvalidOperationException("Original index support surface unavailable");
                    contact=frame.Surface.WorldPosition(supportVertex);
                }
                sourceRig.transform.position=supportTarget+rotation*(position-contact);
            }
            else if (ringPose)
            { PoseHand(ringThumbCurl, amount, ringFingerCurl); AlignRingGrip(); }
            else if (palmedPose)
            { sourceRig.transform.position = initialRigPosition; PosePalmed(palmedThumbCurl, palmedFingerCurl); frame = new MetricHandContactFrame(supportSurface.CaptureAfterInput(), thumbVertex, indexVertex); AlignPalmedGrip(frame); } // same contact input as the selection solve
            else if (!LeftHand && current != null && !string.IsNullOrEmpty(current.Resource))
            {
                // A previous ring grip left the other fingers flexed; restore them before the original pencil pose.
                if (ringPoseUsed) { foreach (var joint in ringOtherJoints) sourceRig.Control(joint.controlIndex).localRotation = joint.baseline; ringPoseUsed = false; frame = sourceContact.Pose(sourceRig.transform.position - initialRigPosition, amount, amount); }
                AlignPencilGrip(frame);
            }
            else if (FingerCotton)
            {
                // The fingers that do not hold the cotton are bent and hang lower than the pinch, up to 26 mm into the skin, at any pitch of the wrist.
                // The hand is turned about the pinch onto its thumb side, so that they stay above the skin.
                var ahead = Vector3.ProjectOnPlane(poseRoot.forward, surfaceNormalForPose).normalized;
                var turn = Quaternion.AngleAxis(config.SwabRollDegrees, ahead) * Quaternion.AngleAxis(-config.SwabLiftDegrees, Vector3.Cross(surfaceNormalForPose, ahead));
                // Then level, about the normal of the skin, towards the surgeon's side; this keeps the distance to the skin. Not all the way: the wrist would cover the cotton.
                var wrist = Vector3.ProjectOnPlane(turn * (sourceRig.SkinBone(0).position - frame.PinchCenter), surfaceNormalForPose);
                turn = Quaternion.AngleAxis(Mathf.Clamp(Vector3.SignedAngle(wrist, Vector3.ProjectOnPlane(surgeonDirection, surfaceNormalForPose), surfaceNormalForPose), -config.SwabYawDegrees, config.SwabYawDegrees), surfaceNormalForPose) * turn;
                sourceRig.transform.SetPositionAndRotation(grip.position + turn * (sourceRig.transform.position - frame.PinchCenter), turn * sourceRig.transform.rotation);
            }
            else sourceRig.transform.position += grip.position - frame.PinchCenter;
            sourceSkin.Evaluate();
        }

        // Insertion witnesses: 5 = thumb distal phalanx head (IP joint), 17 = ring-finger distal phalanx head (DIP joint).
        private bool threadPinchSolved;private Quaternion threadPinchThumb;
        internal float ThreadPinchGap{get;private set;}=float.NaN;
        // Thumb opposition toward the index pad for a thread pinch, within the ring grip's opposition limit. Rigid placement does not change the gap,
        // so one solve at the current finger curl serves every later frame.
        private float threadPinchThumbAmount=1;
        internal static int PadsComparedForTest;
        private void ComparePadsForTest()
        {
            var whole=supportSurface.CaptureAfterInput();
            foreach(int pad in new[]{thumbVertex,indexVertex}){float off=Vector3.Distance(whole.WorldPosition(pad),sourceSkin.PosedWorldVertex(pad));if(off>FullInfluenceHandSkin.BakeToleranceMetres)throw new InvalidOperationException("Finger pad skinned alone is "+off.ToString("R")+" m off the whole hand skin");}
            PadsComparedForTest++;
        }
        private void SolveThreadPinch(float restoreAmount)
        {
            // Thumb curl (within the recorded 0..1 range) and opposition (within the ring grip limit) that bring the thumb pad to the index pad,
            // solved at the full index curl with the other fingers relaxed, then the fingers return to this frame's curl.
            var control=sourceRig.Control(3);float bestGap=float.PositiveInfinity,bestAmount=1,bestTurn=0;Quaternion best=Quaternion.identity;
            for(float thumbAmount=1;thumbAmount>=-0.001f;thumbAmount-=0.05f)
            {
                sourceContact.SetControls(sourceRig.transform.position-initialRigPosition,Mathf.Max(0,thumbAmount),1);foreach(var joint in supportRelaxedJoints)sourceRig.Control(joint.controlIndex).localRotation=joint.baseline;
                var start=control.localRotation;float budget=config.MaximumThumbOppositionDegrees;
                for(int pass=0;pass<6&&budget>0.01f;pass++)
                {
                    // Only the two pads are read, so only they are skinned.
                    sourceRig.Evaluate();var root=sourceRig.SkinBone(3).position;
                    var turn=Quaternion.FromToRotation(sourceSkin.PosedWorldVertex(thumbVertex)-root,sourceSkin.PosedWorldVertex(indexVertex)-root);
                    turn.ToAngleAxis(out float angle,out var axis);if(angle>180)angle-=360;if(Mathf.Abs(angle)<0.05f||axis==Vector3.zero)break;
                    angle=Mathf.Clamp(angle,-budget,budget);budget-=Mathf.Abs(angle);control.rotation=Quaternion.AngleAxis(angle,axis)*control.rotation;
                }
                sourceRig.Evaluate();float gap=Vector3.Distance(sourceSkin.PosedWorldVertex(thumbVertex),sourceSkin.PosedWorldVertex(indexVertex));
                if(ComparePoseForTest)ComparePadsForTest();
                if(gap<bestGap){bestGap=gap;bestAmount=Mathf.Max(0,thumbAmount);best=control.localRotation;bestTurn=Quaternion.Angle(start,best);}
            }
            threadPinchThumb=best;threadPinchThumbAmount=bestAmount;threadPinchSolved=true;ThreadPinchGap=bestGap;
            sourceContact.Pose(sourceRig.transform.position-initialRigPosition,Mathf.Clamp01(restoreAmount),Mathf.Clamp01(restoreAmount));foreach(var joint in supportRelaxedJoints)sourceRig.Control(joint.controlIndex).localRotation=joint.baseline;
            Debug.Log("DCL_SUPPORT_THREAD_PINCH gapMm="+(bestGap*1000).ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" thumbCurl="+bestAmount.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+" turnDeg="+bestTurn.ToString("F1",System.Globalization.CultureInfo.InvariantCulture));
        }
        private Vector3 ThumbInsertion => sourceRig.SkinBone(5).position;
        private Vector3 RingInsertion => sourceRig.SkinBone(17).position;

        private void AlignRingGrip()
        {
            // Thumb and ring finger sit in the two authored finger rings; the index finger points along the shank toward the working tip.
            // The thumb takes whichever ring keeps the wrist on the surgeon's side. Rigid registration only: no mesh, scale or finger-length change.
            var a = poseRoot.TransformPoint(ringLocalA); var b = poseRoot.TransformPoint(ringLocalB);
            var middle = (a + b) * .5f;
            var forward = poseRoot.TransformPoint(tipLocal) - middle;
            var thumb = ThumbInsertion; var ring = RingInsertion;
            var pivot = (thumb + ring) * .5f;
            // Roll reference: the original index pad direction recorded at selection, before the index is laid on the shank,
            // so placing the index does not feed back into the hand roll.
            var indexDirection = sourceRig.transform.TransformDirection(ringIndexDirection);
            Quaternion best = Quaternion.identity; float bestScore = float.NegativeInfinity;
            foreach (bool thumbOnA in new[] { true, false })
            {
                var target = thumbOnA ? b - a : a - b;
                var source = ring - thumb;
                if (source == Vector3.zero || target == Vector3.zero) continue;
                var rotation = Quaternion.FromToRotation(source, target);
                var index = Vector3.ProjectOnPlane(rotation * indexDirection, target);
                var along = Vector3.ProjectOnPlane(forward, target);
                if (index != Vector3.zero && along != Vector3.zero) rotation = Quaternion.FromToRotation(index, along) * rotation;
                float score = Vector3.Dot(rotation * (sourceRig.SkinBone(2).position - pivot), surgeonDirection);
                if (score > bestScore) { bestScore = score; best = rotation; }
            }
            var t = sourceRig.transform;
            t.SetPositionAndRotation(middle + best * (t.position - pivot), best * t.rotation);
            // The rig is a child of the grip: move the grip without moving the registered rig (no-op once the grip sits at the rings).
            var rigPosition = t.position; grip.position = middle; t.position = rigPosition;
            sourceRig.Evaluate();
        }

        // The ring grip is solved in one fixed thumb/ring assignment, so it depends on the tool only. A solve takes about 0.2 s, in the middle of a
        // drag for the clamp, so the solutions ship in Resources/RingGripCache.bytes (see StartupCache) and are kept once read; without a matching
        // entry the grip is solved at the first pickup. The self-test compares each with a fresh solve; DCL_STARTUP_CACHE ring_grip MISS in its log means the file is out of date.
        // After a change of the solver, the hand, its settings or a ring instrument, run a player with
        //   -batchmode -nographics -surgerySelfTest -surgeryWriteRingGripCache <file>
        // until DCL_HAND_GRIP_SELF_TEST PASS and copy <file> to Assets/Resources/RingGripCache.bytes. The entries do not depend on the patient.
        private const string RingGripAlgorithm = "ring grip 1";
        private static StartupCache ringGripCache;
        private bool solveRingFresh; private string ringHandInputs;

        // Hashes what is stored in the assets, not positions measured on the posed hand or instrument: those round differently wherever the hand is.
        private string RingGripKey()
        {
            void Parts(StartupCache.Key k, string resource)
            {
                foreach (var part in Resources.Load<GameObject>(resource).GetComponentsInChildren<Transform>(true))
                {
                    k.Add(part.name).Add(new[] { part.localPosition, part.localScale }).Add(new[] { part.localRotation });
                    var mesh = part.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null; if (mesh == null) continue;
                    k.Add(new[] { mesh.bounds.center, mesh.bounds.extents }); if (mesh.isReadable) k.Add(mesh.vertices);
                }
            }
            if (ringHandInputs == null)
                using (var hand = new StartupCache.Key(config.HandResource))
                using (var counts = originalMesh.GetBonesPerVertex())
                using (var weights = originalMesh.GetAllBoneWeights())
                {
                    Parts(hand, config.HandResource);
                    foreach (var binding in new[] { "ProcedureHands/Original323/source323-metric-finger-input-f", "ProcedureHands/Original323/source323-metric-contact-a" }) hand.Add(Resources.Load<TextAsset>(binding).text.Replace("\r", ""));
                    ringHandInputs = hand.Add(originalMesh.vertices).Add(originalMesh.bindposes).Add(counts.ToArray()).Add(weights.ToArray())
                        .Add(config.RingCurlSteps).Add(config.MaximumFingerFlexScale).Add(config.MaximumThumbOppositionDegrees).Add(config.RingIndexExtension).Add(config.RingSupportFlexMax).Add(config.RingContactTolerance)
                        .Add(config.RingSupportSteps).Add(config.RingSupportIterations).Done();
                }
            using var key = new StartupCache.Key(RingGripAlgorithm);
            key.Add(ringHandInputs).Add(current.Resource).Add(current.Scale).Add(current.ContactCurl).Add(new[] { current.TipAnchor }); Parts(key, current.Resource);
            return key.Done();
        }

        private void SelectRing()
        {
            if (!ringSolutions.TryGetValue(current, out var stored))
            {
                var clock = System.Diagnostics.Stopwatch.StartNew(); ringGripCache ??= new StartupCache("RingGripCache", "ring_grip", "-surgeryWriteRingGripCache");
                string key = RingGripKey(); var bytes = solveRingFresh ? null : ringGripCache.Find(key);
                if (bytes != null)
                {
                    using var reader = new System.IO.BinaryReader(new System.IO.MemoryStream(bytes));
                    stored = new RingSolution { Thumb = reader.ReadSingle(), Finger = reader.ReadSingle(), IndexDirection = StartupCache.Read<Vector3>(reader)[0], Pose = StartupCache.Read<Quaternion>(reader), FromFile = true };
                    Debug.Log("DCL_STARTUP_CACHE ring_grip HIT tool=" + current.Resource + " ms=" + clock.Elapsed.TotalMilliseconds.ToString("F1"));
                }
                else
                {
                    SolveRingCurl(); SolveRingFingers();
                    stored = new RingSolution { Thumb = ringThumbCurl, Finger = ringFingerCurl, IndexDirection = ringIndexDirection, Pose = ringFingerPose };
                    if (!solveRingFresh)
                    {
                        var buffer = new System.IO.MemoryStream();
                        using (var writer = new System.IO.BinaryWriter(buffer)) { writer.Write(stored.Thumb); writer.Write(stored.Finger); StartupCache.Write(writer, new[] { stored.IndexDirection }); StartupCache.Write(writer, stored.Pose); }
                        ringGripCache.Store(key, buffer.ToArray());
                    }
                }
                ringSolutions[current] = stored;
            }
            ringThumbCurl = stored.Thumb; ringFingerCurl = stored.Finger; ringIndexDirection = stored.IndexDirection; ringFingerPose = stored.Pose; ringFingersSolved = true;
        }

        // Picking the same ring tool up again must give the hand of a fresh solve, skin vertex by skin vertex. A fresh
        // solve starts from the hand where the selection happens, so the two differ by rounding (measured below 0.5 um).
        private void VerifyRingReuse(int tool, bool clamp)
        {
            Vector3[] Hand(out double selectMs)
            {
                selected = int.MinValue; var clock = System.Diagnostics.Stopwatch.StartNew(); Select(tool, clamp); selectMs = clock.Elapsed.TotalMilliseconds;
                UpdatePose(Vector3.zero, Vector3.up, Quaternion.AngleAxis(config.ApproachYawDegrees, Vector3.up) * Vector3.forward, true, false, 1 / config.PoseResponse);
                return Array.ConvertAll(handVertices, v => sourceSkin.WorldVertex(v));
            }
            if (!ringSolutions.TryGetValue(current, out var stored)) throw new InvalidOperationException("Ring grip was not stored: " + current.Resource);
            var reused = Hand(out double reusedMs); ringSolutions.Remove(current); solveRingFresh = true; Vector3[] fresh; double freshMs; try { fresh = Hand(out freshMs); } finally { solveRingFresh = false; }
            float worst = 0; for (int i = 0; i < fresh.Length; i++) worst = Mathf.Max(worst, Vector3.Distance(reused[i], fresh[i]));
            Debug.Log("DCL_RING_REUSE tool=" + tool + " clamp=" + clamp + " vertices=" + fresh.Length + " worst-difference-m=" + worst.ToString("R") + " from-file=" + stored.FromFile + " reused-select-ms=" + reusedMs.ToString("F1") + " fresh-select-ms=" + freshMs.ToString("F1"));
            if (!(worst <= 1e-5f)) throw new InvalidOperationException("Reused ring grip differs from a fresh solve by " + worst.ToString("R") + " m: " + current.Resource);
        }

        // Pick the original thumb/finger control amounts whose thumb-to-ring-finger span best matches the authored ring spacing.
        private void SolveRingCurl()
        {
            float spacing = Vector3.Distance(ringLocalA, ringLocalB), bestError = float.PositiveInfinity;
            int steps = Mathf.Max(1, config.RingCurlSteps);
            for (int i = 0; i <= steps; i++)
                for (int j = 0; j <= steps; j++)
                {
                    float thumb = (float)i / steps, finger = config.MaximumFingerFlexScale * j / steps;
                    PoseHand(thumb, current.ContactCurl, finger);
                    float error = Mathf.Abs(Vector3.Distance(ThumbInsertion, RingInsertion) - spacing);
                    if (error < bestError) { bestError = error; ringThumbCurl = thumb; ringFingerCurl = finger; }
                }
        }

        private void CollectInstrumentProxies(Transform instance, Renderer[] rings)
        {
            Vector3 Local(Transform t, Vector3 p) => poseRoot.InverseTransformPoint(t.TransformPoint(p));
            foreach (var filter in instance.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                var t = filter.transform; var b = filter.sharedMesh.bounds; var e = b.extents; var name = filter.name;
                // Thinnest bounds axis = ring axis / shank thickness; authored parts carry no scale or shear in poseRoot.
                int thin = e.x <= e.y && e.x <= e.z ? 0 : e.y <= e.z ? 1 : 2;
                var thinAxis = poseRoot.InverseTransformDirection(t.TransformDirection(thin == 0 ? Vector3.right : thin == 1 ? Vector3.up : Vector3.forward)).normalized;
                if (name.StartsWith("FingerRing", StringComparison.Ordinal))
                {
                    float outer = Mathf.Max(thin == 0 ? 0 : e.x, Mathf.Max(thin == 1 ? 0 : e.y, thin == 2 ? 0 : e.z)), tube = e[thin];
                    instrumentProxies.Add(new InstrumentProxy { Kind = 0, Name = name, A = Local(t, b.center), Axis = thinAxis, Major = outer - tube, Minor = tube });
                }
                else if (name.StartsWith("HandleShank", StringComparison.Ordinal))
                {
                    // The two diagonal corners of the shank bounds in its flat plane: the end nearer a finger ring is the ring end.
                    var ends = new List<Vector3>();
                    for (int corner = 0; corner < 4; corner++)
                    {
                        var offset = e; offset[thin] = 0;
                        int u = thin == 0 ? 1 : 0, v = thin == 2 ? 1 : 2;
                        offset[u] = (corner & 1) == 0 ? -e[u] + e[thin] : e[u] - e[thin];
                        offset[v] = (corner & 2) == 0 ? -e[v] + e[thin] : e[v] - e[thin];
                        ends.Add(Local(t, b.center + offset));
                    }
                    float RingDistance(Vector3 p) => Mathf.Min(Vector3.Distance(p, ringLocalA), Vector3.Distance(p, ringLocalB));
                    int ring = 0; for (int corner = 1; corner < 4; corner++) if (RingDistance(ends[corner]) < RingDistance(ends[ring])) ring = corner;
                    // Issue #111 proxy review: the authored shank is a tapered, slightly bent tube (needle driver: radius 2.3 mm at the
                    // box lock, 3.1 mm at the ring), so one capsule of the largest half-thickness along the bounds diagonal sat up to
                    // 0.8 mm outside it. The shank is split at its authored cross sections (vertex groups along the diagonal) into
                    // tapered segments whose centres and radii are measured from the mesh itself.
                    var mesh = filter.sharedMesh;
                    if (!mesh.isReadable) throw new InvalidOperationException("Handle shank mesh must be CPU-readable for its contact proxy: " + current.Resource + "/" + name);
                    var axis = (ends[3 - ring] - ends[ring]).normalized; var points = Array.ConvertAll(mesh.vertices, v => Local(t, v));
                    Array.Sort(points, (p, q) => Vector3.Dot(p - ends[ring], axis).CompareTo(Vector3.Dot(q - ends[ring], axis)));
                    var sections = new List<(Vector3 centre, float radius)>(); int first = 0;
                    for (int i = 1; i <= points.Length; i++)
                    {
                        // A gap along the axis wider than the tube half-thickness starts the next authored cross section.
                        if (i < points.Length && Vector3.Dot(points[i] - points[i - 1], axis) <= e[thin]) continue;
                        var centre = Vector3.zero; for (int k = first; k < i; k++) centre += points[k]; centre /= i - first;
                        float radius = 0; for (int k = first; k < i; k++) radius = Mathf.Max(radius, Vector3.ProjectOnPlane(points[k] - centre, axis).magnitude);
                        sections.Add((centre, radius)); first = i;
                    }
                    if (sections.Count < 2) throw new InvalidOperationException("Handle shank has fewer than two cross sections: " + current.Resource + "/" + name);
                    for (int i = 0; i + 1 < sections.Count; i++)
                        instrumentProxies.Add(new InstrumentProxy { Kind = 1, Name = name, A = sections[i].centre, B = sections[i + 1].centre, Minor = sections[i].radius, Major = sections[i + 1].radius });
                }
                else if (name == "BoxLock")
                    instrumentProxies.Add(new InstrumentProxy { Kind = 2, Name = name, A = Local(t, b.center), B = e });
            }
            int count(int kind) { var names = new HashSet<string>(); foreach (var p in instrumentProxies) if (p.Kind == kind) names.Add(p.Name); return names.Count; }
            if (count(0) != 2 || count(1) != 2 || count(2) != 1 || rings.Length != 2)
                throw new InvalidOperationException("Ring instrument needs two FingerRing, two HandleShank and one BoxLock part: " + current.Resource);
        }

        // The index rests on its shank or the box lock it runs into; the middle finger supports the ring-finger ring or the start of
        // that ring's own shank (the shank whose ring end lies nearest the ring centre).
        private static Predicate<InstrumentProxy> IndexRest(string shank) => p => p.Name == shank || p.Kind == 2;
        private Predicate<InstrumentProxy> MiddleSupport(string ring)
        {
            var centre = instrumentProxies.Find(p => p.Name == ring).A; string own = null; float nearest = float.PositiveInfinity;
            foreach (var proxy in instrumentProxies) if (proxy.Kind == 1 && Vector3.Distance(proxy.A, centre) < nearest) { nearest = Vector3.Distance(proxy.A, centre); own = proxy.Name; }
            return p => p.Name == ring || p.Name == own;
        }

        // A3: the thumb rests on the thenar-side ring or on the handle shanks, between which the ratchet sits.
        private static Predicate<InstrumentProxy> ThumbRest(string ring) => p => p.Name == ring || p.Kind == 1;

        private InstrumentProxy NearestProxy(int kind, Vector3 local)
        {
            InstrumentProxy best = default; float nearest = float.PositiveInfinity;
            foreach (var proxy in instrumentProxies) if (proxy.Kind == kind && proxy.Distance(local) < nearest) { nearest = proxy.Distance(local); best = proxy; }
            return best;
        }

        // Rotate a control so that its rendered skin bone turns by the world rotation `turn` about its own joint.
        private void TurnControl(int control, Quaternion turn)
        {
            var skin = sourceRig.SkinBone(control).rotation;
            sourceRig.Control(control).localRotation *= Quaternion.Inverse(skin) * turn * skin;
            sourceRig.Evaluate();
        }

        // Turn a finger at its MCP until its contact error is inside half the tolerance: each step swings the chosen surface point
        // toward its goal direction at its own distance from the joint. Steps can alternate between two parts, so the MCP rotation
        // with the smallest error seen is kept. Selection-time captures only.
        // admissible (optional): candidates it rejects are never kept; if it rejects every candidate the aim fails visibly.
        private void AimControl(int control, Func<HandSurfaceSnapshot, (Vector3 point, Vector3 goal, float error)> solve, Predicate<HandSurfaceSnapshot> admissible = null)
        {
            var best = sourceRig.Control(control).localRotation; float bestError = float.PositiveInfinity;
            for (int iteration = 0; iteration <= config.RingSupportIterations; iteration++)
            {
                var snapshot = supportSurface.CaptureAfterInput();
                var (point, goal, error) = solve(snapshot);
                bool allowed = admissible == null || admissible(snapshot);
                if (allowed && error < bestError) { bestError = error; best = sourceRig.Control(control).localRotation; }
                if (allowed && error <= config.RingContactTolerance * .5f || iteration == config.RingSupportIterations) break;
                var joint = sourceRig.SkinBone(control).position;
                TurnControl(control, Quaternion.FromToRotation(point - joint, goal - joint));
            }
            if (float.IsPositiveInfinity(bestError)) throw new InvalidOperationException("No aim of control " + control + " is admissible: " + current.Resource);
            sourceRig.Control(control).localRotation = best; sourceRig.Evaluate();
        }

        // Smallest height of the hand above the operative plane over the approach pitches the tool is posed at (hover and pressed),
        // in poseRoot space, where the registered hand does not depend on the approach yaw or the pointer position. A finger
        // cannot pass through the operative surface in any pose; `offset` is a poseRoot-space shift of the whole hand.
        private float OperativeClearance(HandSurfaceSnapshot snapshot, Vector3 offset)
        {
            float best = float.PositiveInfinity, approach = selected == 7 ? config.ScissorsApproachDegrees : config.ApproachDegrees;
            foreach (bool pressed in new[] { false, true })
            {
                float pitch = (approach + (pressed && !LeftHand ? config.ContactPitchDegrees : 0)) * Mathf.Deg2Rad;
                var up = new Vector3(0, Mathf.Cos(pitch), Mathf.Sin(pitch)); // operative normal: poseRoot = LookRotation(shaft, normal)
                float lift = pressed && !LeftHand ? 0 : config.HoverLift;
                foreach (int vertex in handVertices) best = Mathf.Min(best, Vector3.Dot(poseRoot.InverseTransformPoint(snapshot.WorldPosition(vertex)) + offset - tipLocal, up) + lift);
            }
            return best;
        }

        // One aiming step: push the deepest overlapping vertex out of its instrument part first; otherwise bring the nearest vertex
        // onto the nearest contact part. `moving` are the finger vertices the MCP turn can move usefully.
        // allowedDepth: penetration left alone before the deepest vertex is pushed out (ring grip: half its contact tolerance).
        private (Vector3 point, Vector3 goal, float gap) ContactStep(HandSurfaceSnapshot snapshot, int[] moving, Predicate<InstrumentProxy> touches, float allowedDepth = float.NaN)
        {
            int nearestVertex = moving[0], deepestVertex = -1; float gap = float.PositiveInfinity, deepest = -(float.IsNaN(allowedDepth) ? config.RingContactTolerance * .5f : allowedDepth);
            InstrumentProxy contact = default, deep = default;
            foreach (var proxy in instrumentProxies)
                foreach (int vertex in moving)
                {
                    float distance = proxy.Distance(poseRoot.InverseTransformPoint(snapshot.WorldPosition(vertex)));
                    if (distance < deepest) { deepest = distance; deepestVertex = vertex; deep = proxy; }
                    if (touches(proxy) && distance < gap) { gap = distance; nearestVertex = vertex; contact = proxy; }
                }
            bool clear = deepestVertex < 0;
            var point = snapshot.WorldPosition(clear ? nearestVertex : deepestVertex);
            var goal = poseRoot.TransformPoint((clear ? contact : deep).Closest(poseRoot.InverseTransformPoint(point)));
            return (point, goal, clear ? Mathf.Abs(gap) : -deepest);
        }

        private float MinimumProxyDistance(HandSurfaceSnapshot surface, int[] vertices, Predicate<InstrumentProxy> which)
        {
            float best = float.PositiveInfinity;
            foreach (var proxy in instrumentProxies)
                if (which(proxy))
                    foreach (int vertex in vertices)
                        best = Mathf.Min(best, proxy.Distance(poseRoot.InverseTransformPoint(surface.WorldPosition(vertex))));
            return best;
        }

        // One-off per ring-tool selection (selection-time surface captures only; UpdatePose reuses the stored control rotations).
        // Index: PIP/DIP control rotation reduced to config.RingIndexExtension of the source contact pose, the pad witness swung onto
        // the nearer shank on its box-lock side, then MCP steps until the index surface meets the shank or box lock without overlap.
        // Middle: uniform scaling k in [0, RingSupportFlexMax] of its source baseline flexion (smallest support gap that keeps it out
        // of the other parts), then MCP steps until its middle/distal phalanx meets the ring-finger ring or that ring's shank start.
        private void SolveRingFingers()
        {
            PoseHand(ringThumbCurl, current.ContactCurl, ringFingerCurl);
            var surface = supportSurface.CaptureAfterInput();
            ringIndexDirection = sourceRig.transform.InverseTransformDirection(surface.WorldPosition(indexVertex) - sourceRig.SkinBone(2).position);
            // Solve in one fixed thumb/ring assignment (no surgeon direction: the first ring takes the thumb), so the result does not
            // depend on the previous pose. The instrument halves are mirror images, so the control rotations serve either assignment.
            var surgeon = surgeonDirection; surgeonDirection = Vector3.zero;
            AlignRingGrip();
            surgeonDirection = surgeon;
            for (int i = 1; i < 3; i++)
                sourceRig.Control(indexControls[i]).localRotation = Quaternion.Slerp(Quaternion.identity, sourceRig.Control(indexControls[i]).localRotation, config.RingIndexExtension);
            sourceRig.Evaluate();
            var mcpLocal = poseRoot.InverseTransformPoint(sourceRig.SkinBone(indexControls[0]).position);
            // The whole shank (its segments run ring end first), as one line from its ring end, for the first placement step.
            var segments = instrumentProxies.FindAll(p => p.Kind == 1 && p.Name == NearestProxy(1, mcpLocal).Name);
            var shank = segments[0]; shank.B = segments[segments.Count - 1].B;
            var d = (shank.B - shank.A).normalized; float length = Vector3.Distance(shank.A, shank.B);
            var outward = Vector3.ProjectOnPlane(mcpLocal - shank.A, d).normalized;
            bool placed = false;
            AimControl(indexControls[0], snapshot =>
            {
                if (!placed)
                {
                    // First step: the original pad witness onto the shank surface line facing the MCP, at the pad's own distance
                    // from the MCP, on the box-lock-side root.
                    placed = true;
                    var pad = poseRoot.InverseTransformPoint(snapshot.WorldPosition(indexVertex));
                    float reach = Vector3.Distance(pad, mcpLocal);
                    var w = shank.A + outward * shank.Minor - mcpLocal;
                    float b = Vector3.Dot(w, d), disc = b * b - (w.sqrMagnitude - reach * reach);
                    float along = Mathf.Clamp(disc >= 0 ? -b + Mathf.Sqrt(disc) : -b, 0, length);
                    return (snapshot.WorldPosition(indexVertex), poseRoot.TransformPoint(shank.A + outward * shank.Minor + d * along), float.PositiveInfinity);
                }
                // Then: contact/clearance steps against the shank.
                return ContactStep(snapshot, indexFingerVertices, IndexRest(shank.Name));
            });
            var ringProxy = NearestProxy(0, poseRoot.InverseTransformPoint(RingInsertion));
            var support = MiddleSupport(ringProxy.Name);
            int steps = Mathf.Max(1, config.RingSupportSteps); float bestK = 0, bestGap = float.PositiveInfinity;
            for (int step = 0; step <= steps; step++)
            {
                float k = config.RingSupportFlexMax * step / steps;
                for (int i = 0; i < 3; i++) sourceRig.Control(middleControls[i]).localRotation = Quaternion.SlerpUnclamped(Quaternion.identity, middleBaseline[i], k);
                var snapshot = supportSurface.CaptureAfterInput();
                float gap = Mathf.Abs(MinimumProxyDistance(snapshot, middleFingerVertices, support));
                // Only flexions that keep the whole middle finger out of the other instrument parts are candidates.
                bool clear = MinimumProxyDistance(snapshot, middleFingerVertices, p => !support(p)) >= -config.RingContactTolerance * .5f;
                if (clear && gap < bestGap) { bestGap = gap; bestK = k; }
            }
            for (int i = 0; i < 3; i++) sourceRig.Control(middleControls[i]).localRotation = Quaternion.SlerpUnclamped(Quaternion.identity, middleBaseline[i], bestK);
            // Points near the MCP barely move when it turns, so the middle and distal phalanx surfaces carry the support contact.
            AimControl(middleControls[0], snapshot => ContactStep(snapshot, middleDistalVertices, support));
            ringFingerPose = new Quaternion[6];
            for (int i = 0; i < 3; i++) { ringFingerPose[i] = sourceRig.Control(indexControls[i]).localRotation; ringFingerPose[3 + i] = sourceRig.Control(middleControls[i]).localRotation; }
            ringFingersSolved = true;
        }

        // Contact witnesses for the self-test, measured on the rendered skin of the current pose.
        private void MeasureRingFingers()
        {
            var vertices = sourceSkin.OutputVertices; var output = sourceSkin.OutputTransform;
            float Gap(int[] finger, Predicate<InstrumentProxy> which)
            {
                float best = float.PositiveInfinity;
                foreach (var proxy in instrumentProxies) if (which(proxy)) foreach (int vertex in finger) best = Mathf.Min(best, proxy.Distance(poseRoot.InverseTransformPoint(output.TransformPoint(vertices[vertex]))));
                return best;
            }
            var shankName = NearestProxy(1, poseRoot.InverseTransformPoint(sourceRig.SkinBone(indexControls[0]).position)).Name;
            RingIndexGap = Gap(indexFingerVertices, IndexRest(shankName));
            RingMiddleGap = Gap(middleFingerVertices, MiddleSupport(NearestProxy(0, poseRoot.InverseTransformPoint(RingInsertion)).Name));
            RingFingerPenetration = -Mathf.Min(0, Mathf.Min(Gap(indexFingerVertices, p => true), Gap(middleFingerVertices, p => true)));
        }

        // Larger of the two joint-to-ring distances for the better thumb/ring assignment.
        public float RingInsertionOffset
        {
            get
            {
                var a = poseRoot.TransformPoint(ringLocalA); var b = poseRoot.TransformPoint(ringLocalB);
                var thumb = ThumbInsertion; var ring = RingInsertion;
                return Mathf.Min(Mathf.Max(Vector3.Distance(thumb, a), Vector3.Distance(ring, b)), Mathf.Max(Vector3.Distance(thumb, b), Vector3.Distance(ring, a)));
            }
        }

        // Original thumb/index input, then the proxy flexion of the other three fingers (and, once solved, the index-on-shank and
        // middle-support controls), then a bone-only rig evaluation, then a clamped single-joint thumb opposition toward the ring finger.
        // No surface capture: the caller's final skin evaluation renders the pose.
        private void PoseHand(float thumb, float index, float others, bool opposeThumb = true)
        {
            sourceContact.Pose(sourceRig.transform.position - initialRigPosition, thumb, index);
            for (int i = 0; i < ringOtherJoints.Length; i++)
                sourceRig.Control(ringOtherJoints[i].controlIndex).localRotation = ringOtherJoints[i].baseline * Quaternion.SlerpUnclamped(Quaternion.identity, otherFingerDelta[i], others);
            if (ringFingersSolved)
                for (int i = 0; i < 3; i++)
                {
                    sourceRig.Control(indexControls[i]).localRotation = ringFingerPose[i];
                    sourceRig.Control(middleControls[i]).localRotation = ringFingerPose[3 + i];
                }
            ringPoseUsed = true;
            // Opposition reads only skin bones; the rig is evaluated again after it.
            sourceRig.Evaluate();
            if (!opposeThumb) return;
            float spacing = Vector3.Distance(ringLocalA, ringLocalB);
            var root = sourceRig.SkinBone(3).position; var thumbJoint = ThumbInsertion; var ringJoint = RingInsertion;
            var toward = thumbJoint - ringJoint;
            if (toward == Vector3.zero || thumbJoint == root) return;
            var desired = ringJoint + toward.normalized * spacing;
            var turn = Quaternion.FromToRotation(thumbJoint - root, desired - root);
            turn.ToAngleAxis(out float angle, out var axis);
            if (angle > 180) angle -= 360;
            angle = Mathf.Clamp(angle, -config.MaximumThumbOppositionDegrees, config.MaximumThumbOppositionDegrees);
            var control = sourceRig.Control(3);
            control.rotation = Quaternion.AngleAxis(angle, axis) * control.rotation;
            sourceRig.Evaluate();
        }

        private static void ValidateGrips(Tool tool)
        {
            if (tool == null) return;
            if (tool.Grips == null || tool.Grips.Length == 0) throw new ArgumentException("Tool needs an explicit grip mode: " + tool.Resource);
            for (int i = 0; i < tool.Grips.Length; i++)
                if (!Enum.IsDefined(typeof(GripMode), tool.Grips[i]) || Array.IndexOf(tool.Grips, tool.Grips[i]) != i)
                    throw new ArgumentException("Unknown or repeated grip mode on tool: " + tool.Resource);
            tool.ActiveGrip = tool.Grips[0];
        }

        /// <summary>Switch the selected tool to its next declared grip. Returns null when the tool declares only one grip.</summary>
        public GripMode? ToggleGrip()
        {
            if (current == null || current.Grips.Length < 2) return null;
            current.ActiveGrip = current.Grips[(Array.IndexOf(current.Grips, current.ActiveGrip) + 1) % current.Grips.Length];
            int tool = selected; bool clamp = clamped; selected = int.MinValue; Select(tool, clamp);
            return current.ActiveGrip;
        }
        public GripMode? ActiveGrip => current == null ? (GripMode?)null : current.ActiveGrip;

        // Ring proxies (torus) from CollectInstrumentProxies, in poseRoot space. The two rings lie in the instrument plane.
        private void MeasurePalmedInstrument()
        {
            var rings = instrumentProxies.FindAll(p => p.Kind == 0);
            instrumentNormalLocal = rings[0].Axis;
            ringHalfThickness = Mathf.Max(rings[0].Minor, rings[1].Minor);
            ringOuterRadius = Mathf.Max(rings[0].Major + rings[0].Minor, rings[1].Major + rings[1].Minor);
            boxLockLocal = instrumentProxies.Find(p => p.Kind == 2).A;
            if (!(ringHalfThickness > 0) || ringHalfThickness >= ringOuterRadius || Vector3.Cross(rings[0].Axis, rings[1].Axis).sqrMagnitude > ringHalfThickness * ringHalfThickness / (ringOuterRadius * ringOuterRadius))
                throw new InvalidOperationException("Finger rings are not flat in one instrument plane: " + current.Resource);
        }

        // Smallest proxy surface distance (negative inside) of a world point, over the selected instrument parts.
        private float ProxyGap(Vector3 world, Predicate<InstrumentProxy> which)
        {
            var local = poseRoot.InverseTransformPoint(world); float best = float.PositiveInfinity;
            foreach (var proxy in instrumentProxies) if (which(proxy)) best = Mathf.Min(best, proxy.Distance(local));
            return best;
        }
        private string RingAt(Vector3 world) => NearestProxy(0, poseRoot.InverseTransformPoint(world)).Name;
        // Inside a finger ring = inside its outer disc (outer radius, tube thickness), hole included.
        private bool InRing(Vector3 world)
        {
            var local = poseRoot.InverseTransformPoint(world);
            foreach (var proxy in instrumentProxies)
                if (proxy.Kind == 0) { var d = local - proxy.A; float h = Vector3.Dot(d, proxy.Axis); if ((d - proxy.Axis * h).magnitude < proxy.Major + proxy.Minor && Mathf.Abs(h) < proxy.Minor) return true; }
            return false;
        }

        // Rigid registration only. Thenar witness on one ring face, ring/little proximal witnesses on the other ring's face,
        // palm facing the instrument plane. Of the ring assignments and plane sides whose index points toward the box lock,
        // the one that keeps the wrist on the surgeon's side wins.
        private void PalmedTransform(MetricHandContactFrame frame, out Quaternion rotation, out Vector3 pivot, out Vector3 target, out Vector3 thenarRing, out Vector3 ulnarRing)
        {
            var a = poseRoot.TransformPoint(ringLocalA); var b = poseRoot.TransformPoint(ringLocalB);
            var middle = (a + b) * .5f; var normal = poseRoot.TransformDirection(instrumentNormalLocal);
            var shaft = Vector3.ProjectOnPlane(poseRoot.TransformPoint(boxLockLocal) - middle, normal);
            var thenar = frame.Surface.WorldPosition(thenarVertex);
            var ulnar = (frame.Surface.WorldPosition(ringProximalVertex) + frame.Surface.WorldPosition(littleProximalVertex)) * .5f;
            var wrist = sourceRig.SkinBone(2).position;
            var palmar = -Vector3.Cross(sourceRig.SkinBone(7).position - wrist, sourceRig.SkinBone(19).position - wrist);
            if (palmar == Vector3.zero || ulnar == thenar || shaft == Vector3.zero) throw new InvalidOperationException("Original palmed grip frame collapsed.");
            pivot = (thenar + ulnar) * .5f;
            var source = Quaternion.Inverse(Quaternion.LookRotation(ulnar - thenar, palmar)); // witness line exact, palm turned to it
            float bestScore = float.NegativeInfinity, bestSide = 0; bool bestOnA = true; rotation = Quaternion.identity; target = middle; thenarRing = a; ulnarRing = b;
            foreach (bool onA in new[] { true, false })
                foreach (float side in new[] { 1f, -1f })
                {
                    // The aimed index and thumb belong to one assignment: once fixed at selection, approach yaw does not flip it.
                    if (palmedSide != 0 && (onA != thenarOnA || side != palmedSide)) continue;
                    var ta = (onA ? a : b) + normal * side * ringHalfThickness; var tb = (onA ? b : a) + normal * side * ringHalfThickness;
                    var r = Quaternion.LookRotation(tb - ta, -side * normal) * source;
                    // Keep the hand on the box-lock side of the rings; the index MCP aim (not a turn of the hand) reaches the shank.
                    if (Vector3.Dot(r * sourceRig.transform.TransformDirection(palmedIndexDirection), shaft) < 0) continue;
                    float score = Vector3.Dot(r * (wrist - pivot), surgeonDirection);
                    if (score > bestScore) { bestScore = score; rotation = r; target = (ta + tb) * .5f + normal * side * palmedLift; thenarRing = onA ? a : b; ulnarRing = onA ? b : a; bestOnA = onA; bestSide = side; }
                }
            if (float.IsNegativeInfinity(bestScore)) throw new InvalidOperationException("Palmed grip: no ring assignment points the index toward the box lock: " + current.Resource);
            thenarOnA = bestOnA; lastPalmedSide = bestSide;
        }

        private void AlignPalmedGrip(MetricHandContactFrame frame)
        {
            PalmedTransform(frame, out var rotation, out var pivot, out var target, out _, out _);
            // The rig is a child of the grip anchor: move the anchor first, then place the rig, so the anchor does not drag the hand.
            var t = sourceRig.transform; var position = t.position; var orientation = t.rotation;
            grip.position = (poseRoot.TransformPoint(ringLocalA) + poseRoot.TransformPoint(ringLocalB)) * .5f;
            t.SetPositionAndRotation(target + rotation * (position - pivot), rotation * orientation);
            sourceRig.Evaluate();
        }

        // The curl search (36 surface captures) runs once per tool. A later selection repeats only the solver's last
        // assignment step (one capture) and reuses the stored result when that step picks the same ring assignment and
        // plane side; otherwise it solves again. The self-test checks that a reused result equals a fresh solve.
        private void SelectPalmed()
        {
            // The original contact input reads the rig offset from its initial position, so solve from that position: the result
            // then does not depend on where the hand was when the tool was selected. Each pose re-registers the rig afterwards.
            sourceRig.transform.position = initialRigPosition; sourceRig.Evaluate();
            if (palmedSolutions.TryGetValue(current.Resource, out var stored))
            {
                palmedSide = 0; palmedLift = 0;
                PosePalmed(stored.Thumb, stored.Finger);
                var frame = new MetricHandContactFrame(supportSurface.CaptureAfterInput(), thumbVertex, indexVertex);
                RecordPalmedIndex(frame);
                PalmedTransform(frame, out _, out _, out _, out _, out _);
                if (thenarOnA == stored.OnA && lastPalmedSide == stored.Side)
                {
                    palmedThumbCurl = stored.Thumb; palmedFingerCurl = stored.Finger; palmedSide = stored.Side; palmedLift = stored.Lift;
                    palmedIndexAim = stored.Aim; palmedIndexDirection = stored.IndexDirection; palmedAimed = true;
                    return;
                }
            }
            SolvePalmedCurl();
            palmedSolutions[current.Resource] = new PalmedSolution { Thumb = palmedThumbCurl, Finger = palmedFingerCurl, Side = palmedSide, Lift = palmedLift, OnA = thenarOnA, Aim = palmedIndexAim, IndexDirection = palmedIndexDirection };
        }

        // Once per tool/grip selection: pick the thumb and middle/ring/little curl that keeps the hand out of the instrument and
        // puts the thenar (C2), ring and little proximal (C3), middle (C4, A1) witnesses closest to their ring surfaces
        // (smallest worst gap). Selection-time captures only; each pose afterwards uses one capture.
        private void SolvePalmedCurl()
        {
            int steps = Mathf.Max(1, config.RingCurlSteps); palmedSide = 0; palmedLift = 0;
            bool bestFeasible = false; float bestError = float.PositiveInfinity, bestClearance = float.NegativeInfinity;
            for (int i = 0; i <= steps; i++)
                for (int j = 0; j <= steps; j++)
                {
                    float thumb = (float)i / steps, finger = config.MaximumFingerFlexScale * j / steps;
                    PosePalmed(thumb, finger);
                    var frame = new MetricHandContactFrame(supportSurface.CaptureAfterInput(), thumbVertex, indexVertex);
                    RecordPalmedIndex(frame);
                    PalmedTransform(frame, out var rotation, out var pivot, out var target, out var thenarPoint, out var ulnarPoint);
                    Vector3 Map(int vertex) => target + rotation * (frame.Surface.WorldPosition(vertex) - pivot);
                    // The rig has not moved yet, so the rings are identified from poseRoot, which does not depend on the hand.
                    string thenarRing = RingAt(thenarPoint), ulnarRing = RingAt(ulnarPoint);
                    float Gap(IEnumerable<int> set, Predicate<InstrumentProxy> which) { float best = float.PositiveInfinity; foreach (int v in set) best = Mathf.Min(best, ProxyGap(Map(v), which)); return best; }
                    float clearance = Mathf.Min(Gap(palmedFingerVertices, p => true), Gap(palmedThumbVertices, p => true));
                    float error = Mathf.Max(Mathf.Max(Mathf.Abs(Gap(thenarVertices, p => p.Name == thenarRing)), Mathf.Abs(Gap(middleFingerVertices, MiddleSupport(ulnarRing)))),
                        Mathf.Max(Mathf.Abs(Gap(ringProximalVertices, p => p.Name == ulnarRing)), Mathf.Abs(Gap(littleProximalVertices, p => p.Name == ulnarRing))));
                    bool feasible = clearance >= -config.PalmedPenetrationTolerance;
                    bool better = feasible != bestFeasible ? feasible : feasible ? error < bestError : clearance > bestClearance;
                    if (better) { bestFeasible = feasible; bestError = error; bestClearance = clearance; palmedThumbCurl = thumb; palmedFingerCurl = finger; }
                }
            if (!bestFeasible) Debug.LogWarning("DCL_PALMED_GRIP no curl keeps the fingers out of the instrument; least penetration-m=" + (-bestClearance).ToString("R"));
            // Then aim the index onto the shank or box lock (A2) and the thumb pad onto the thenar-side ring (A3) with the ring grip's
            // MCP aiming step, in the assignment the current surgeon direction picks, and keep the two control rotations.
            PosePalmed(palmedThumbCurl, palmedFingerCurl);
            var chosen = new MetricHandContactFrame(supportSurface.CaptureAfterInput(), thumbVertex, indexVertex);
            RecordPalmedIndex(chosen);
            AlignPalmedGrip(chosen);
            palmedSide = lastPalmedSide;
                        // A3 (thumb on the upper ring or ratchet) is not reachable with the original rig: the thumb keeps its solved curl and is
            // only held out of the instrument (user decision 2026-11-16). Only the index is aimed (A2).
            AimControl(7, snapshot => ContactStep(snapshot, indexFingerVertices, p => p.Kind != 0, 0), snapshot => OperativeClearance(snapshot, Vector3.zero) > 0);
            palmedIndexAim = sourceRig.Control(7).localRotation; palmedAimed = true;
            // The palm over the rings and the aimed index can still sit in the instrument, which lies flat in its plane: lift the whole
            // hand off the plane, once per selection, until the deepest skin point is at half the penetration tolerance.
            var lifted = supportSurface.CaptureAfterInput(); float deepest = 0;
            foreach (int vertex in handVertices) deepest = Mathf.Min(deepest, ProxyGap(lifted.WorldPosition(vertex), p => true));
            palmedLift = Mathf.Max(0, -deepest - config.PalmedPenetrationTolerance * .5f);
            float operative = OperativeClearance(lifted, instrumentNormalLocal * palmedSide * palmedLift);
            if (!(operative > 0)) throw new InvalidOperationException("Palmed grip: the lifted hand crosses the operative plane by " + (-operative).ToString("R") + " m: " + current.Resource);
        }

        private void RecordPalmedIndex(MetricHandContactFrame frame) =>
            palmedIndexDirection = sourceRig.transform.InverseTransformDirection(frame.IndexWorldPosition - sourceRig.SkinBone(2).position);

        // Original thumb/index input and proxy curls (no ring-grip opposition), then the aimed index and thumb MCPs once solved.
        private void PosePalmed(float thumb, float fingers)
        {
            PoseHand(thumb, config.PalmedIndexCurl, fingers, false);
            if (!palmedAimed) return;
            sourceRig.Control(7).localRotation = palmedIndexAim;
            sourceRig.Evaluate();
        }

        // Self-test for the palmed needle-holder grip (issue #111): contacts C1-C6 and penetration, measured on the rendered skin
        // against the same instrument proxies as the ring-grip finger check.
        private void VerifyPalmedGrip(int tool)
        {
            var declared = config.Tools[tool];
            if (Array.IndexOf(declared.Grips, GripMode.Palmed) < 0) throw new InvalidOperationException("Tool " + tool + " declares no palmed grip.");
            declared.ActiveGrip = GripMode.Palmed;
            float tolerance = config.PalmedContactTolerance, worstContact = float.NegativeInfinity, worstPenetration = 0; int poses = 0;
            var report = new System.Text.StringBuilder();
            // Pass 1 solves; pass 2 reuses the stored solution, so the reused pose meets the same checks.
            foreach (bool reuse in new[] { false, true })
            {
            if (!reuse) palmedSolutions.Remove(declared.Resource);
            selected = int.MinValue; Select(tool);
            foreach (bool pressed in new[] { false, true })
                foreach (float yaw in new[] { config.ApproachYawDegrees, -config.ApproachYawDegrees })
                {
                    UpdatePose(Vector3.zero, Vector3.up, Quaternion.AngleAxis(yaw, Vector3.up) * Vector3.forward, pressed, false, 1 / config.PoseResponse);
                    var vertices = sourceSkin.OutputVertices; var output = sourceSkin.OutputTransform;
                    Vector3 Point(int vertex) => output.TransformPoint(vertices[vertex]);
                    float Gap(IEnumerable<int> set, Predicate<InstrumentProxy> which) { float best = float.PositiveInfinity; foreach (int v in set) best = Mathf.Min(best, ProxyGap(Point(v), which)); return best; }
                    var a = poseRoot.TransformPoint(ringLocalA); var b = poseRoot.TransformPoint(ringLocalB);
                    string thenarRing = RingAt(thenarOnA ? a : b), ulnarRing = RingAt(thenarOnA ? b : a);
                    string where = " reuse=" + reuse + " pressed=" + pressed + " yaw=" + yaw.ToString("R");
                    // C1: no finger or thumb joint inside either ring.
                    foreach (int bone in new[] { 3, 4, 5, 7, 8, 9, 11, 12, 13, 15, 16, 17, 19, 20, 21 })
                        if (InRing(sourceRig.SkinBone(bone).position)) throw new InvalidOperationException("Palmed grip: joint " + bone + " inside a finger ring" + where);
                    // C2 thenar / C3 ring and little proximal phalanges / C4 middle finger (A1) / C5 index on shank or box lock (A2) / C6 thumb pad (A3).
                    var gaps = new[]
                    {
                        ("thenar", Gap(thenarVertices, p => p.Name == thenarRing)),
                        ("ring-proximal", Gap(ringProximalVertices, p => p.Name == ulnarRing)),
                        ("little-proximal", Gap(littleProximalVertices, p => p.Name == ulnarRing)),
                        ("middle", Gap(middleFingerVertices, MiddleSupport(ulnarRing))),
                        ("index", Gap(indexFingerVertices, p => p.Kind != 0)),
                        ("thumb", Gap(thumbPadVertices, ThumbRest(thenarRing))),
                    };
                    if (poses == 0) CaptureGripShot("palmed"); // before the checks, so a failing pose is also on record
                    float deepest = 0; int deepVertex = -1; string deepPart = "";
                    foreach (int vertex in handVertices)
                    {
                        var local = poseRoot.InverseTransformPoint(Point(vertex));
                        foreach (var proxy in instrumentProxies) { float d = proxy.Distance(local); if (d < deepest) { deepest = d; deepVertex = vertex; deepPart = proxy.Name; } }
                    }
                    if (poses == 0)
                    {
                        var boxLock = instrumentProxies.Find(x => x.Kind == 2); float worstDifference = 0;
                        foreach (int vertex in handVertices)
                        {
                            var local = poseRoot.InverseTransformPoint(Point(vertex));
                            worstDifference = Mathf.Max(worstDifference, Vector3.Distance(boxLock.EllipsoidClosest(local), boxLock.EllipsoidClosest(local, 48)));
                        }
                        Debug.Log("DCL_ELLIPSOID_NEWTON steps=" + InstrumentProxy.EllipsoidNewtonSteps + " points=" + handVertices.Length + " worst-closest-point-difference-vs-48-bisection-m=" + worstDifference.ToString("R"));
                        if (worstDifference > config.PalmedPenetrationTolerance * .01f) throw new InvalidOperationException("Ellipsoid Newton closest point differs from bisection by " + worstDifference.ToString("R") + " m");
                    }
                    float penetration = -deepest; worstPenetration = Mathf.Max(worstPenetration, penetration);
                    report.Append(where).Append(" penetration-m=").Append(penetration.ToString("R"));
                    if (deepVertex >= 0) report.Append(" deepest=").Append(deepPart).Append("/bone").Append(dominantBoneOf[deepVertex]);
                    // A3 (thumb on the upper ring or ratchet) is not reachable with the original rig; by user decision (2026-11-16) the thumb
                    // gap is reported only, and the thumb is held to the penetration check like the rest of the hand.
                    foreach (var (name, gap) in gaps) { report.Append(' ').Append(name).Append("-m=").Append(gap.ToString("R")); if (name != "thumb") worstContact = Mathf.Max(worstContact, gap); }
                    foreach (var (name, gap) in gaps) if (name != "thumb" && gap > tolerance) throw new InvalidOperationException("Palmed grip: " + name + " not in contact, gap-m=" + gap.ToString("R") + report);
                    if (penetration > config.PalmedPenetrationTolerance) throw new InvalidOperationException("Palmed grip: hand enters the instrument by " + penetration.ToString("R") + " m" + report);
                    if (WorkingTip != Vector3.up * (pressed ? 0 : config.HoverLift) || sourceRig.transform.lossyScale != Vector3.one || SurfaceClearance <= 0)
                        throw new InvalidOperationException("Palmed grip moved the tip, changed hand scale or crossed the operative plane" + where + " tip=" + WorkingTip.ToString("R") + " scale=" + sourceRig.transform.lossyScale.ToString("R") + " clearance-m=" + SurfaceClearance.ToString("R"));
                    poses++;
                }
            }
            declared.ActiveGrip = declared.Grips[0]; selected = int.MinValue; Select(tool);
            UpdatePose(Vector3.zero, Vector3.up, Quaternion.AngleAxis(config.ApproachYawDegrees, Vector3.up) * Vector3.forward, false, false, 1 / config.PoseResponse);
            CaptureGripShot("ring");
            // Cost evidence: ring and palmed pose updates, alternated in rounds so machine load affects both alike.
            var clock = new System.Diagnostics.Stopwatch(); var milliseconds = new[] { 0.0, 0.0, 0.0, 0.0 }; const int rounds = 5, moves = 8; // ponytail: fixed sample count, enough for a mean; add a profile input if it becomes a gate
            for (int round = 0; round < rounds; round++)
                foreach (var mode in new[] { GripMode.Ring, GripMode.Palmed })
                {
                    int slot = mode == GripMode.Ring ? 0 : 2;
                    declared.ActiveGrip = mode; selected = int.MinValue; clock.Restart(); Select(tool); milliseconds[slot + 1] += clock.Elapsed.TotalMilliseconds;
                    clock.Restart();
                    for (int move = 0; move < moves; move++)
                        UpdatePose(Vector3.zero, Vector3.up, Quaternion.AngleAxis(move % 2 == 0 ? config.ApproachYawDegrees : -config.ApproachYawDegrees, Vector3.up) * Vector3.forward, move % 2 == 0, false, 1 / config.PoseResponse);
                    milliseconds[slot] += clock.Elapsed.TotalMilliseconds;
                }
            // Reuse evidence: a selection that reuses the stored result must equal a fresh solve at the same surgeon direction.
            PalmedSolution State() => new PalmedSolution { Thumb = palmedThumbCurl, Finger = palmedFingerCurl, Side = palmedSide, Lift = palmedLift, OnA = thenarOnA, Aim = palmedIndexAim, IndexDirection = palmedIndexDirection };
            declared.ActiveGrip = GripMode.Palmed; selected = int.MinValue; clock.Restart(); Select(tool); double reusedMs = clock.Elapsed.TotalMilliseconds; var reused = State();
            palmedSolutions.Clear(); selected = int.MinValue; clock.Restart(); Select(tool); double freshMs = clock.Elapsed.TotalMilliseconds; var fresh = State();
            // The curl grid and ring assignment must match. The index aim and lift start from the hand where the selection
            // happens, so they can differ; the difference is logged, and pass 2 above checks the reused pose.
            bool same = reused.Thumb == fresh.Thumb && reused.Finger == fresh.Finger && reused.Side == fresh.Side && reused.OnA == fresh.OnA;
            string Text(PalmedSolution x) => "thumb=" + x.Thumb.ToString("R") + " finger=" + x.Finger.ToString("R") + " side=" + x.Side + " onA=" + x.OnA + " lift-m=" + x.Lift.ToString("R");
            Debug.Log("DCL_PALMED_REUSE curls-and-assignment-same=" + same + " index-aim-difference-deg=" + Quaternion.Angle(reused.Aim, fresh.Aim).ToString("R") + " lift-difference-m=" + Mathf.Abs(reused.Lift - fresh.Lift).ToString("R")
                + " reused-select-ms=" + reusedMs.ToString("F1") + " fresh-select-ms=" + freshMs.ToString("F1") + " reused " + Text(reused) + " fresh " + Text(fresh));
            if (!same) throw new InvalidOperationException("Palmed grip: reused curls or ring assignment differ from a fresh solve.");
            declared.ActiveGrip = declared.Grips[0]; selected = int.MinValue; Select(tool); Hide();
            Debug.Log("DCL_PALMED_GRIP_COST tool=" + tool + " rounds=" + rounds + " moves=" + moves + " ring-update-avg-ms=" + (milliseconds[0] / (rounds * moves)).ToString("F2") + " palmed-update-avg-ms=" + (milliseconds[2] / (rounds * moves)).ToString("F2")
                + " ring-select-avg-ms=" + (milliseconds[1] / rounds).ToString("F1") + " palmed-select-avg-ms=" + (milliseconds[3] / rounds).ToString("F1"));
            Debug.Log("DCL_PALMED_GRIP_SELF_TEST PASS tool=" + tool + " poses=" + poses + " no-finger-in-ring,thenar,ring-little-proximal,middle,index-shank,thumb-ring,no-penetration worst-gap-m=" + worstContact.ToString("R")
                + " worst-penetration-m=" + worstPenetration.ToString("R") + " lift-m=" + palmedLift.ToString("R") + " thumb-curl=" + palmedThumbCurl.ToString("R") + " finger-curl=" + palmedFingerCurl.ToString("R")
                + " ring-outer-m=" + ringOuterRadius.ToString("R") + " ring-tube-m=" + ringHalfThickness.ToString("R") + report + " clinicalValidation=false");
        }

        // Evidence only (-surgeryGripShot <directory>): opaque renders of the current grip from two fixed views around the grip anchor.
        private readonly List<Renderer> hiddenForShot = new List<Renderer>();
        internal void CaptureGripShot(string label)
        {
            var args = Environment.GetCommandLineArgs(); int option = Array.IndexOf(args, "-surgeryGripShot");
            if (option < 0) return;
            if (option >= args.Length - 1 || !System.IO.Directory.Exists(args[option + 1])) throw new ArgumentException("-surgeryGripShot needs an existing directory");
            float previous = opacity; SetOpacity(1);
            var camera = new GameObject("Grip evidence camera").AddComponent<Camera>();
            var target = new RenderTexture(1200, 900, 24); var pixels = new Texture2D(1200, 900, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.gray; camera.nearClipPlane = .01f; camera.fieldOfView = 40;
                var bounds = new Bounds(WorkingTip, Vector3.zero); int shown = 0;
                foreach (var renderer in instrumentRenderers) if (renderer.enabled && renderer.gameObject.activeInHierarchy) { bounds.Encapsulate(renderer.bounds); shown++; }
                Debug.Log("DCL_GRIP_SHOT_INSTRUMENT " + label + " renderers=" + instrumentRenderers.Length + " shown=" + shown + " bounds-centre=" + bounds.center.ToString("F3") + " size=" + bounds.size.ToString("F3") + " tip=" + WorkingTip.ToString("F3") + " grip=" + grip.position.ToString("F3") + " grip-from-rear-m=" + (rearLocal.z - grip.localPosition.z).ToString("F4") + " pad-half-gap-m=" + (springOpening.magnitude / 2).ToString("F4"));
                if (selected == 4) Debug.Log("DCL_HANDLE_GAP " + HandleGapReport());
                var centre = (grip.position + Wrist) * .5f; float distance = Vector3.Distance(WorkingTip, Forearm) * .9f;
                // Looking from the forearm side (the surgeon direction is zero in the self-test), then from the radial side.
                var side = Vector3.ProjectOnPlane(Wrist - WorkingTip, Vector3.up).normalized;
                // Third view: from below the instrument with every other scene renderer hidden, since the palm and the drape
                // cover the instrument in the scene views. Evidence only (-surgeryGripShot); the renderers are restored below.
                foreach (var (name, direction) in new[] { ("surgeon", side + Vector3.up * .6f), ("lateral", Vector3.Cross(Vector3.up, side) + Vector3.up * .4f), ("palmar-isolated", side * .3f - Vector3.up) })
                {
                    if (name == "palmar-isolated")
                        foreach (var other in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                            if (other.enabled && !other.transform.IsChildOf(poseRoot)) { other.enabled = false; hiddenForShot.Add(other); }
                    camera.transform.SetPositionAndRotation(centre + direction.normalized * distance, Quaternion.LookRotation(-direction, Vector3.up));
                    camera.Render(); RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, 1200, 900), 0, 0); pixels.Apply(); RenderTexture.active = null;
                    var path = System.IO.Path.Combine(args[option + 1], "grip-" + label + "-" + name + ".png");
                    System.IO.File.WriteAllBytes(path, pixels.EncodeToPNG()); Debug.Log("DCL_GRIP_SHOT " + path);
                }
            }
            finally { foreach (var other in hiddenForShot) if (other != null) other.enabled = true; hiddenForShot.Clear(); camera.targetTexture = null; Destroy(camera.gameObject); target.Release(); Destroy(target); Destroy(pixels); SetOpacity(previous); }
        }

        private void AlignPencilGrip(MetricHandContactFrame frame)
        {
            // Original fingertip witnesses and a dorsal surface vertex over the MCP web define the frame.
            // Surface witnesses are engineering correspondences, not certified anatomical pads.
            var web = frame.Surface.WorldPosition(webVertex);
            var shaft = web - frame.PinchCenter;
            var lateral = frame.ThumbWorldPosition - frame.IndexWorldPosition;
            if (shaft == Vector3.zero || Vector3.Cross(shaft, lateral) == Vector3.zero)
                throw new InvalidOperationException("Original pencil grip frame collapsed.");
            var source = Quaternion.LookRotation(shaft, Vector3.Cross(shaft, lateral));
            var target = Quaternion.LookRotation(poseRoot.forward, poseRoot.up);
            var rotation = target * Quaternion.Inverse(source);
            // Choose the roll from the original wrist, so the forearm enters from the surgeon's side
            // even when the scalpel shaft follows the incision rather than the camera.
            var wrist = Vector3.ProjectOnPlane(rotation * (sourceRig.SkinBone(0).position - web), poseRoot.forward);
            var toward = Vector3.ProjectOnPlane(surgeonDirection, poseRoot.forward);
            if (wrist != Vector3.zero && toward != Vector3.zero)
                rotation = Quaternion.FromToRotation(wrist, toward) * rotation;
            var support = poseRoot.TransformPoint(rearLocal);
            rotation = ClearanceRoll(frame, web, support, rotation) * rotation;
            var rigPosition = sourceRig.transform.position;
            grip.position = support - poseRoot.forward * shaft.magnitude;
            sourceRig.transform.position = support + rotation * (rigPosition - web);
            sourceRig.transform.rotation = rotation * sourceRig.transform.rotation;
            sourceRig.Evaluate();
            if (current.Resource == "ProcedureTools/scalpel") CloseOnHandle(frame, web, support, rotation);
            // Spring forceps open along local x. Turn them about their own shaft so the arms open from thumb to index and each finger
            // presses its arm from outside. Working tip, rear end and grip anchor lie on that shaft and stay put.
            if (current.Resource == "ProcedureTools/tissue_forceps")
            {
                springOpening = Vector3.ProjectOnPlane(rotation * lateral, poseRoot.forward);
                toolVisual.localRotation = Quaternion.AngleAxis(Vector3.SignedAngle(poseRoot.right, springOpening, poseRoot.forward), Vector3.forward);
            }
        }
        private Vector3 springOpening;
        private Vector3[] handleTriangles; // shown instrument surface in poseRoot space, three corners per triangle
        private Vector2 handleFaces; // flat faces of the handle along local x: thumb or index side at -x and +x

        // The pencil pose closes on the wide side of a flat handle. The scalpel stands on its edge, so thumb and index each turn about one
        // joint until the fingertip rests on its flat face, at the height of the shaft. The turn is solved on the rigid fingertip: no surface capture.
        private void CloseOnHandle(MetricHandContactFrame frame, Vector3 web, Vector3 support, Quaternion rotation)
        {
            if (handleTriangles == null) ReadHandle();
            Vector3 Local(Vector3 world) => poseRoot.InverseTransformPoint(world);
            Vector3 Placed(int vertex) => support + rotation * (frame.Surface.WorldPosition(vertex) - web);
            float thumbSide = Mathf.Sign(Local(Placed(thumbVertex)).x - Local(Placed(indexVertex)).x);
            foreach (var (witness, pads, joint, side) in new[] { (thumbVertex, thumbPadVertices, 4, thumbSide), (indexVertex, supportPadVertices, indexControls[0], -thumbSide) })
            {
                var root = sourceRig.SkinBone(joint).position; var turn = Quaternion.identity; float face = side > 0 ? handleFaces.y : -handleFaces.x;
                for (int pass = 0; pass < 6; pass++)
                {
                    float nearest = float.PositiveInfinity;
                    foreach (int vertex in pads) nearest = Mathf.Min(nearest, side * Local(root + turn * (Placed(vertex) - root)).x);
                    var from = root + turn * (Placed(witness) - root);
                    var to = from + poseRoot.right * (side * (face - nearest)) - poseRoot.up * Local(from).y;
                    turn = Quaternion.FromToRotation(from - root, to - root) * turn;
                }
                var control = sourceRig.Control(joint); control.rotation = turn * control.rotation;
            }
            sourceRig.Evaluate();
        }
        private void ReadHandle()
        {
            var corners = new List<Vector3>(); handleFaces = Vector2.zero;
            foreach (var renderer in instrumentRenderers)
            {
                // The raised marks are never drawn. The import must keep the meshes CPU-readable, as for the ring handles.
                if (renderer.name.StartsWith("No3GripMark_", StringComparison.Ordinal) || !renderer.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                var toPose = poseRoot.worldToLocalMatrix * renderer.localToWorldMatrix; var vertices = filter.sharedMesh.vertices;
                foreach (int index in filter.sharedMesh.triangles)
                {
                    var corner = toPose.MultiplyPoint3x4(vertices[index]); corners.Add(corner);
                    handleFaces.x = Mathf.Min(handleFaces.x, corner.x); handleFaces.y = Mathf.Max(handleFaces.y, corner.x);
                }
            }
            if (corners.Count == 0) throw new InvalidOperationException("No surface on the held tool: " + current.Resource);
            handleTriangles = corners.ToArray();
        }
        // Signed distance from the shown hand surface to the instrument surface, negative inside the steel, for the given vertices.
        private float HandleGap(IEnumerable<int> vertices)
        {
            float least = float.PositiveInfinity;
            foreach (int vertex in vertices)
            {
                var point = poseRoot.InverseTransformPoint(sourceSkin.WorldVertex(vertex)); float best = float.PositiveInfinity; int winding = 0;
                for (int i = 0; i < handleTriangles.Length; i += 3)
                {
                    var a = handleTriangles[i]; var b = handleTriangles[i + 1]; var c = handleTriangles[i + 2];
                    if (Vector3.Cross(b - a, c - a).sqrMagnitude < 1e-20f) continue;
                    best = Mathf.Min(best, Vector3.Distance(point, NearestOnTriangle(point, a, b, c)));
                    // Inside when a ray along the handle's thickness (local x) leaves through more faces than it enters.
                    float Side(Vector3 u, Vector3 v) => (v.y - u.y) * (point.z - u.z) - (v.z - u.z) * (point.y - u.y);
                    float ab = Side(a, b), bc = Side(b, c), ca = Side(c, a), area = ab + bc + ca;
                    if (area == 0 || !(ab >= 0 && bc >= 0 && ca >= 0 || ab < 0 && bc < 0 && ca < 0)) continue;
                    if ((bc * a.x + ca * b.x + ab * c.x) / area > point.x) winding += area > 0 ? 1 : -1;
                }
                least = Mathf.Min(least, winding != 0 ? -best : best);
            }
            return least;
        }
        private static Vector3 NearestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a; float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap); if (d1 <= 0 && d2 <= 0) return a;
            var bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp); if (d3 >= 0 && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2; if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
            var cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp); if (d6 >= 0 && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6; if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4; if (va <= 0 && d4 >= d3 && d5 >= d6) return b + (c - b) * ((d4 - d3) / (d4 - d3 + d5 - d6));
            float scale = 1 / (va + vb + vc); return a + ab * (vb * scale) + ac * (vc * scale);
        }
        internal string HandleGapReport()
        {
            if (handleTriangles == null) ReadHandle();
            var report = "thumb-pad-mm=" + (HandleGap(thumbPadVertices) * 1000).ToString("F2") + " index-pad-mm=" + (HandleGap(supportPadVertices) * 1000).ToString("F2") + " by-bone-mm=";
            foreach (int bone in new SortedSet<int>(dominantBoneOf)) report += bone + ":" + (HandleGap(System.Linq.Enumerable.Where(System.Linq.Enumerable.Range(0, dominantBoneOf.Length), v => dominantBoneOf[v] == bone)) * 1000).ToString("F2") + " ";
            return report + "faces=" + handleFaces.ToString("F5") + " web-drift-mm=" + (Vector3.Distance(sourceSkin.WorldVertex(webVertex), poseRoot.TransformPoint(rearLocal)) * 1000).ToString("F3");
        }
        internal bool ToolInHand => toolVisual != null;
        // The cable modelled on the held instrument (cautery pencil, vessel sealer), if it has one: HeldToolCable draws the whole cable in its place.
        internal Renderer CableModel => toolVisual == null ? null : Array.Find(instrumentRenderers, r => r != null && r.name.EndsWith("Cable", StringComparison.Ordinal));
        // Where that cable leaves the handle, and which way. It leaves in the handle's axis and bends away from it, so the edge of its bounds nearest the axis is its start.
        internal void CableStart(Renderer cable, float radius, out Vector3 start, out Vector3 back)
        {
            var b = cable.GetComponent<MeshFilter>().sharedMesh.bounds; Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity;
            for (int k = 0; k < 8; k++) { var p = poseRoot.InverseTransformPoint(cable.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1 : 1, (k & 2) == 0 ? -1 : 1, (k & 4) == 0 ? -1 : 1)))); low = Vector3.Min(low, p); high = Vector3.Max(high, p); }
            float y = Mathf.Abs(low.y) < Mathf.Abs(high.y) ? low.y + radius : high.y - radius;
            start = poseRoot.TransformPoint(new Vector3((low.x + high.x) / 2, y, low.z)); back = poseRoot.forward;
        }
        internal Vector3 ToolFace => toolVisual.up;
        internal Vector3 ToolShaft => toolVisual.forward;

        // Narrows the roll arcs to those that keep one glove vertex, at d from the web, clear of the tangent plane; false when none is left.
        private static bool NarrowRoll(ref List<Vector2> arcs, ref List<Vector2> next, Vector3 d, Vector3 axisLocal, Vector3 normalLocal, Vector3 crossLocal, float normalAxis, float baseRequired)
        {
            float along = Vector3.Dot(axisLocal, d);
            float a = Vector3.Dot(normalLocal, d) - along * normalAxis, b = Vector3.Dot(crossLocal, d);
            float squared = a * a + b * b, required = baseRequired - along * normalAxis;
            if (required <= 0 && required * required >= squared) return true;
            float radius = Mathf.Sqrt(squared);
            if (radius == 0 || required > radius) return false;
            float centre = Mathf.Atan2(b, a), half = Mathf.Acos(Mathf.Clamp(required / radius, -1, 1));
            next.Clear();
            foreach (var arc in arcs)
                for (int wrap = -1; wrap <= 1; wrap++)
                {
                    float start = Mathf.Max(arc.x, centre - half + wrap * 2 * Mathf.PI);
                    float end = Mathf.Min(arc.y, centre + half + wrap * 2 * Mathf.PI);
                    if (start <= end) next.Add(new Vector2(start, end));
                }
            var swap = arcs; arcs = next; next = swap; return arcs.Count > 0;
        }
        // The vertices are divided over threads, each narrowing its own arcs. An arc ends at the largest start and the smallest end among its
        // vertices, whatever their order, so what the parts have in common equals passing over the vertices one by one.
        private const int RollParts = 16;
        private readonly List<Vector2>[] rollArcs = new List<Vector2>[RollParts], rollScratch = new List<Vector2>[RollParts];
        internal static int LiftsComparedForTest,NeedleLiftsComparedForTest;internal static bool ComparePoseForTest; // self-test: every roll must equal the one found vertex by vertex, every needle hand and support hand lift the one from every skin height
        private Quaternion ClearanceRoll(MetricHandContactFrame frame, Vector3 web, Vector3 support, Quaternion rotation)
        {
            var roll = ClearanceRoll(frame, web, support, rotation, false);
            if (ComparePoseForTest && !roll.Equals(ClearanceRoll(frame, web, support, rotation, true))) throw new InvalidOperationException("Hand roll differs from the search vertex by vertex");
            return roll;
        }
        private Quaternion ClearanceRoll(MetricHandContactFrame frame, Vector3 web, Vector3 support, Quaternion rotation, bool oneByOne)
        {
            if (surfaceNormalForPose == Vector3.zero) return Quaternion.identity;
            // Intersect the analytic roll arcs that keep the rendered hand above the tangent plane.
            // The surgeon-side half circle preserves forearm entry. No angular sampling or tip lift.
            var arcs = clearanceArcs; var next = clearanceScratch;
            arcs.Clear(); arcs.Add(new Vector2(-Mathf.PI / 2, Mathf.PI / 2));
            var axis = poseRoot.forward; var normal = surfaceNormalForPose;
            // Same arcs as rotating every vertex: the axis and normal are rotated back once instead,
            // and the triple product n.(axis x R d) becomes d.(n' x axis').
            var inverse = Quaternion.Inverse(rotation); var axisLocal = inverse * axis; var normalLocal = inverse * normal;
            var crossLocal = Vector3.Cross(normalLocal, axisLocal); float normalAxis = Vector3.Dot(normal, axis);
            float baseRequired = config.MinimumClearance - Vector3.Dot(normal, support - surfaceOrigin);
            var world = frame.Surface.WorldPositions;
            if (oneByOne)
            {
                foreach (int vertex in handVertices)
                    if (!NarrowRoll(ref arcs, ref next, world[vertex] - web, axisLocal, normalLocal, crossLocal, normalAxis, baseRequired)) return Quaternion.identity;
            }
            else
            {
                System.Threading.Tasks.Parallel.For(0, RollParts, part =>
                {
                    var own = rollArcs[part] ??= new List<Vector2>(); var scratch = rollScratch[part] ??= new List<Vector2>(); own.Clear(); own.Add(new Vector2(-Mathf.PI / 2, Mathf.PI / 2));
                    for (int i = (int)((long)handVertices.Length * part / RollParts), end = (int)((long)handVertices.Length * (part + 1) / RollParts); i < end; i++)
                        if (!NarrowRoll(ref own, ref scratch, world[handVertices[i]] - web, axisLocal, normalLocal, crossLocal, normalAxis, baseRequired)) { own.Clear(); break; }
                    rollArcs[part] = own; rollScratch[part] = scratch;
                });
                foreach (var part in rollArcs)
                {
                    next.Clear();
                    foreach (var arc in arcs) foreach (var other in part) { float start = Mathf.Max(arc.x, other.x), end = Mathf.Min(arc.y, other.y); if (start <= end) next.Add(new Vector2(start, end)); }
                    if (next.Count == 0) return Quaternion.identity;
                    var swap = arcs; arcs = next; next = swap;
                }
            }
            float nearest = float.PositiveInfinity;
            float best = float.NegativeInfinity;
            var proximal = rotation * (sourceRig.SkinBone(0).position - web);
            var away = SupportOrigin.HasValue ? Vector3.ProjectOnPlane(support - SupportOrigin.Value, axis) : Vector3.zero;
            float desired = Mathf.Atan2(Vector3.Dot(Vector3.Cross(axis, proximal), away), Vector3.Dot(proximal, away));
            foreach (var arc in arcs)
                for(int wrap=-1;wrap<=1;wrap++)
                {
                    float angle = Mathf.Clamp(away==Vector3.zero?0:desired+wrap*2*Mathf.PI, arc.x, arc.y);
                    float score = Vector3.Dot(Quaternion.AngleAxis(angle*Mathf.Rad2Deg,axis)*proximal,away);
                    if(score>best||score==best&&Mathf.Abs(angle)<Mathf.Abs(nearest)){best=score;nearest=angle;}
                }
            return Quaternion.AngleAxis(nearest * Mathf.Rad2Deg, axis);
        }

        private float MinimumGloveDistance(Vector3 origin, Vector3 normal, Matrix4x4 toWorld)
        {
            var min = float.PositiveInfinity;
            if (LeftHand)
                for (int vertex = 0; vertex < sourceSkin.VertexCount; vertex++) min = Mathf.Min(min, Vector3.Dot(toWorld.MultiplyPoint3x4(sourceSkin.LocalVertex(vertex)) - origin, normal));
            else
                foreach (int vertex in handVertices) min = Mathf.Min(min, Vector3.Dot(toWorld.MultiplyPoint3x4(sourceSkin.LocalVertex(vertex)) - origin, normal));
            return min;
        }

        private void BuildAttachment(Attachment kind)
        {
            if (kind == Attachment.None) return;
            if (kind == Attachment.Thread)
            {
                var node = Child("Held ligature", toolVisual);
                var line = node.gameObject.AddComponent<LineRenderer>();
                line.useWorldSpace = false; line.loop = true; line.positionCount = config.ThreadSegments;
                line.widthMultiplier = config.ThreadTubeRadius * 2;
                line.sharedMaterial = Material(config.ThreadColor, config.GloveSmoothness, config.NonMetallic);
                for (var i = 0; i < config.ThreadSegments; i++)
                {
                    var angle = 2 * Mathf.PI * i / config.ThreadSegments;
                    line.SetPosition(i, tipLocal + new Vector3(Mathf.Cos(angle) * config.ThreadRadius, 0, Mathf.Sin(angle) * config.ThreadRadius));
                }
                return;
            }
            if (kind == Attachment.Gauze)
            {
                var pad = Child("Held rolled gauze", toolVisual).gameObject;
                var mesh = GauzeMesh(config.GauzeSize, current.GripAnchor.z, config.GauzePleat, config.GauzeWeavePeriod); owned.Add(mesh);
                pad.AddComponent<MeshFilter>().sharedMesh = mesh; pad.AddComponent<MeshRenderer>().sharedMaterial = config.GauzeMaterial;
                return;
            }
            if (kind == Attachment.Suction)
            {
                var steel = Material(config.SteelColor, config.SteelSmoothness, config.SteelMetallic); PooleTip.Build(toolVisual, steel, Material(Color.black, 0, config.NonMetallic), Material(new Color(.80f, .74f, .72f), .8f, config.NonMetallic), owned);
                return;
            }
            var swab = kind == Attachment.Swab || kind == Attachment.PovidoneSwab;
            var nodeObject = GameObject.CreatePrimitive(swab ? PrimitiveType.Sphere : PrimitiveType.Cube);
            nodeObject.name = swab ? "Held sterile swab" : "Held folded drape corner";
            nodeObject.transform.SetParent(toolVisual, false);
            // The cotton is held in the fingers (surgery lecture, patient preparation 19:16): its lower side lies on the contact point.
            nodeObject.transform.localPosition = swab ? tipLocal + new Vector3(0, config.SwabScale.y * .42f, current.GripAnchor.z * .3f) : tipLocal;
            nodeObject.transform.localScale = swab ? config.SwabScale : Vector3.one;
            // Cotton is dull; only the wet povidone ball shines a little. As a smooth ball it looked like a glass bead (N609).
            if (swab) { var cotton = CottonMesh(); owned.Add(cotton); nodeObject.GetComponent<MeshFilter>().sharedMesh = cotton; }
            else { var folded = FoldedClothMesh(config.ClothScale); owned.Add(folded); nodeObject.GetComponent<MeshFilter>().sharedMesh = folded; nodeObject.transform.localPosition += Vector3.up * (config.ClothScale.y / 2); }
            nodeObject.GetComponent<Renderer>().sharedMaterial = Material(kind == Attachment.PovidoneSwab ? config.PovidoneSwabColor : swab ? config.SwabColor : config.DrapeColor, kind == Attachment.PovidoneSwab ? .35f : .05f, config.NonMetallic);
            // Light goes through cotton and cloth, and what lies under them throws light back: without both the lower half of the wet ball was a black stone (N1010).
            var soft = nodeObject.GetComponent<Renderer>().sharedMaterial; bool wet = kind == Attachment.PovidoneSwab; soft.SetFloat("_Scatter", wet ? .6f : .5f); soft.SetFloat("_Fill", wet ? .45f : .1f);
            Destroy(nodeObject.GetComponent<Collider>());
        }

        // A torn-off ball of cotton, unit diameter: big soft lumps with small tufts on them. Shape is a display choice.
        internal static Mesh CottonMesh()
        {
            const int rows = 40, around = 64;
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= rows; i++)
                for (int k = 0; k <= around; k++)
                {
                    float a = 2 * Mathf.PI * (k % around) / around, b = Mathf.PI * i / rows;
                    var d = new Vector3(Mathf.Sin(b) * Mathf.Cos(a), Mathf.Cos(b), Mathf.Sin(b) * Mathf.Sin(a));
                    float Noise(float f) => (Mathf.PerlinNoise(d.x * f + 27.3f, d.y * f + 23.1f) + Mathf.PerlinNoise(d.y * f + 21.7f, d.z * f + 28.9f) + Mathf.PerlinNoise(d.z * f + 25.2f, d.x * f + 22.4f)) / 3 - .5f;
                    v.Add(d * (.5f + .26f * Noise(1.6f) + .07f * Noise(4.3f) + .03f * Noise(13)));
                    if (i > 0 && k > 0) { int c = i * (around + 1) + k, e = c - around - 1; t.AddRange(new[] { e - 1, e, c - 1, e, c, c - 1 }); }
                }
            var mesh = new Mesh { name = "Cotton ball" }; mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateNormals();
            var n = mesh.normals;
            for (int i = 0; i <= rows; i++) { int first = i * (around + 1), last = first + around; n[first] = n[last] = (n[first] + n[last]).normalized; }
            for (int k = 0; k <= around; k++) { n[k] = Vector3.up; n[rows * (around + 1) + k] = Vector3.down; }
            mesh.normals = n; mesh.RecalculateBounds(); return mesh;
        }

        // A drape folded to a packet: its layers lie on each other with round, uneven edges. As a box it was a green plate in the hand (N1009).
        // Middle in the origin, size in m. Number of layers and unevenness are display choices.
        internal static Mesh FoldedClothMesh(Vector3 size)
        {
            if (!(size.x > 0) || !(size.y > 0) || !(size.z > 0)) throw new ArgumentException("Invalid folded cloth size");
            const int around = 96, flat = 10, plies = 5, bend = 6; float ply = size.y / plies;
            var line = new List<(float share, float outward, float y, int ply)>(); // share of the way to the edge, bulge beyond it, height, layer
            for (int i = 0; i < flat; i++) line.Add(((float)i / flat, 0, size.y / 2, plies - 1));
            for (int p = plies - 1; p >= 0; p--) for (int i = 0; i <= bend; i++) { float b = Mathf.PI * i / bend; line.Add((1, ply / 2 * Mathf.Sin(b), -size.y / 2 + ply * (p + .5f + .5f * Mathf.Cos(b)), p)); }
            for (int i = flat - 1; i >= 0; i--) line.Add(((float)i / flat, 0, -size.y / 2, 0));
            var v = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i < line.Count; i++) for (int k = 0; k <= around; k++)
            {
                float a = 2 * Mathf.PI * (k % around) / around, c = Mathf.Cos(a), s = Mathf.Sin(a), corner = Mathf.Pow(Mathf.Pow(Mathf.Abs(c), 7) + Mathf.Pow(Mathf.Abs(s), 7), -1 / 7f);
                var (share, outward, y, p) = line[i]; float uneven = (Mathf.PerlinNoise(c * 1.7f + p * 5.3f + 9.1f, s * 1.7f + 4.7f) - .5f) * ply * 1.6f;
                var edge = new Vector3(size.x / 2 * corner * c, 0, size.z / 2 * corner * s); var at = edge * share + edge.normalized * (share * (outward + uneven - ply / 2));
                float swell = (Mathf.PerlinNoise(at.x * 45 + 7.3f, at.z * 45 + 3.9f) - .5f) * ply * 1.3f + (Mathf.PerlinNoise(at.x * 150 + 2.3f, at.z * 60 + 8.9f) - .5f) * ply * .4f;
                v.Add(at + Vector3.up * (y + swell * (y / size.y + .5f)));
                if (i > 0 && k > 0) { int b = i * (around + 1) + k, e = b - around - 1; t.AddRange(new[] { e - 1, e, b - 1, e, b, b - 1 }); }
            }
            var mesh = new Mesh { name = "Folded drape" }; mesh.SetVertices(v); mesh.SetTriangles(t, 0); mesh.RecalculateNormals();
            var n = mesh.normals; for (int i = 0; i < line.Count; i++) { int first = i * (around + 1), last = first + around; n[first] = n[last] = (n[first] + n[last]).normalized; }
            for (int k = 0; k <= around; k++) { n[k] = Vector3.up; n[(line.Count - 1) * (around + 1) + k] = Vector3.down; }
            mesh.normals = n; mesh.RecalculateBounds(); return mesh;
        }

        // A gauze sponge folded, slightly rolled and pressed with the fingertips (surgery lecture, haemostasis lecture 00:44 and 02:00): a full pad at the
        // tip, gathered into pleats where the fingers hold it (z = grip) and a loose end behind them. z runs from the tip to the hand; the pad's
        // lower side lies on the contact point. UVs are metres over one 2 x 2 thread repeat.
        internal static Mesh GauzeMesh(Vector3 size, float grip, float pleat, float period)
        {
            if (!(size.x > 0) || !(size.y > 0) || !(size.z > 0) || !(grip > 0) || !(pleat >= 0) || !(period > 0)) throw new ArgumentException("Invalid held gauze shape");
            const int rings = 64, around = 112, plies = 4;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var t = new List<int>();
            float front = -size.x * .75f, end = grip + size.z, along = 0, lastWide = 0, lastZ = front;
            for (int i = 0; i <= rings; i++)
            {
                float z = Mathf.Lerp(front, end, (float)i / rings * (float)i / rings * .35f + (float)i / rings * .65f), cap = Mathf.Clamp01((z - front) / size.x), held = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, grip, z)), loose = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(grip, end, z));
                // Square-shouldered front, as of a folded cloth; a gentle waist under the fingers; the loose end is a flat strip that bends up along the finger.
                float round = Mathf.Pow(1 - Mathf.Pow(1 - cap, 3.6f), 1 / 3.6f), wide = size.x * round * Mathf.Lerp(Mathf.Lerp(1, .74f, held), .62f, loose), thick = size.y * round * Mathf.Lerp(Mathf.Lerp(1, .72f, held), .26f, loose);
                float middle = size.y * .85f * (1 - held) + loose * loose * size.z * .35f, lean = Mathf.Sin(z * 95 + .8f) * size.x * .1f * round;
                if (i > 0) along += Mathf.Sqrt((z - lastZ) * (z - lastZ) + (wide - lastWide) * (wide - lastWide)); lastWide = wide; lastZ = z;
                for (int k = 0; k <= around; k++)
                {
                    float a = 2 * Mathf.PI * (k % around) / around, c = Mathf.Cos(a), s = Mathf.Sin(a);
                    // Rounded-rectangle section, slanting folds over it and creases of cloth that is not pressed flat.
                    float px = Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), .5f), py = Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), .6f);
                    float fold = Mathf.Abs(Mathf.Repeat(px * 1.35f + z * 55 + .2f, 1) - .5f) * 2 - .5f, crease = Mathf.PerlinNoise(px * 2.1f + 5.3f, py * 1.3f + z * 190 + 9.1f) - .5f;
                    // The folded cloth shows its layers at the front and the sides, each a round fold with a groove to the next: without them the pad was a smooth stone in a net (N638).
                    float groove = 1 - Mathf.Sqrt(Mathf.Abs(Mathf.Sin(Mathf.PI * plies * (py + 1) / 2))), rim = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.7f, 1, Mathf.Abs(px))), step = Mathf.PerlinNoise(Mathf.Floor(plies * (py + 1) / 2 * .999f) * 3.7f + (px > 0 ? 11.3f : 2.9f), z * 60) - .5f;
                    float r = pleat * round, x = wide * px * (1 + r * crease + rim * (.16f * step - .14f * groove)) + lean, y = thick * py * (1 + r * 1.6f * fold + r * 1.4f * crease);
                    v.Add(new Vector3(x, middle + y, z + r * crease * size.x * .5f + (1 - cap) * size.x * (.16f * groove - .14f * step))); uv.Add(new Vector2(x + Mathf.Sign(c) * thick * (1 - Mathf.Abs(py)), along) / (2 * period));
                    if (i > 0 && k > 0) { int b = i * (around + 1) + k, d = b - around - 1; t.AddRange(new[] { d - 1, b - 1, d, d, b - 1, b }); }
                }
            }
            int last = rings * (around + 1), centre = v.Count; v.Add((v[last] + v[last + around / 2]) / 2); uv.Add(uv[last]);
            for (int k = 0; k < around; k++) t.AddRange(new[] { last + k, centre, last + k + 1 });
            t.Reverse(); // faces outwards: wound the other way, only the inside of the far side was drawn, and the vessel under the pad showed in it (N822, N638)
            var mesh = new Mesh { name = "Held rolled gauze" }; mesh.SetVertices(v); mesh.SetUVs(0, uv); mesh.SetTriangles(t, 0); mesh.RecalculateNormals();
            var n = mesh.normals; for (int i = 0; i <= rings; i++) { int a = i * (around + 1), b = a + around; n[a] = n[b] = (n[a] + n[b]).normalized; }
            mesh.normals = n; mesh.RecalculateBounds(); return mesh;
        }

        private Material Material(Color color, float smoothness, float metallic)
        {
            var mat = new Material(Shader.Find("DCL/StandardLit")); mat.color = color;
            mat.SetFloat("_Glossiness", smoothness); mat.SetFloat("_Metallic", metallic); if (metallic == config.SteelMetallic) config.SteelDetail?.Invoke(mat); owned.Add(mat); return mat;
        }
        private static Transform Child(string name, Transform parent)
        { var node = new GameObject(name).transform; node.SetParent(parent, false); return node; }
        private static Transform Find(Transform parent, string name)
        { if (parent.name == name) return parent; foreach (Transform child in parent) { var found = Find(child, name); if (found != null) return found; } return null; }
        private static void RestoreMarker(Transform marker)
        {
            var anchor = Find(marker, marker.name + "Anchor") ?? marker;
            var filter = anchor.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return;
            marker.position = anchor.TransformPoint(filter.sharedMesh.bounds.center);
            var renderer = anchor.GetComponent<Renderer>(); if (renderer != null) renderer.enabled = false;
            filter.sharedMesh = null;
        }
        private void OnDestroy()
        { foreach (var item in owned) if (item != null) Destroy(item); }
    }
}
