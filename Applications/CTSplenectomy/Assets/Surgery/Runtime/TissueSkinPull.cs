using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Experimental visual lattice; not measured patient tissue mechanics.
    public sealed class TissueSkinPull
    {
        readonly TissueMotion motion;
        readonly TissueSkinGridEmbedding embedding;
        readonly Vector3[] controls;
        readonly Vector3[] current;
        Vector3[] reusableOffsets;
        readonly int center,iterations,parallelChunks,vertexCount;
        readonly float maximum,damping,fixedStep,grabCompliance;bool held;double recoveryElapsed;
        // shortcut: fixed steps are capped per call; backlog defers motion during sustained overload.
        internal const int MaxRecoveryStepsPerCall=4;
        internal float RecoveryAdvanced {get;private set;}
        internal int LastStepCount {get;private set;}
        static bool Finite(float v)=>float.IsFinite(v);
        static bool Finite(Vector3 v)=>Finite(v.x)&&Finite(v.y)&&Finite(v.z);
        public TissueSkinPull(Vector3[] vertices,Vector3 anchor,float radiusX,float radiusZ,float maximumDisplacement,float inverseMass,float compliance,float damping,int iterations,float fixedStep,int parallelChunks,int gridSide,float supportHeightFraction,float strainStiffening=0,bool compliantGrab=false)
        {
            if(vertices==null||!Finite(anchor)||!Finite(radiusX)||radiusX<=0||!Finite(radiusZ)||radiusZ<=0||!Finite(maximumDisplacement)||maximumDisplacement<=0||!Finite(inverseMass)||inverseMass<=0||!Finite(compliance)||compliance<0||!Finite(damping)||damping<0||damping>1||iterations<=0||parallelChunks<1||parallelChunks>32||gridSide<3||gridSide>9||gridSide%2==0||!Finite(supportHeightFraction)||supportHeightFraction<=0||!Finite(strainStiffening)||strainStiffening<0||!Finite(fixedStep)||fixedStep<=0)throw new ArgumentException("Invalid skin pull inputs");
            // shortcut: the compliant grip is an uncalibrated visual proxy, not a measured force model.
            grabCompliance=compliantGrab?compliance:0;maximum=maximumDisplacement;this.damping=damping;this.iterations=iterations;this.fixedStep=fixedStep;this.parallelChunks=parallelChunks;
            int side=gridSide,half=side/2,baseCount=side*side,inner=side-2;center=half*side+half;
            controls=new Vector3[baseCount+2*inner*inner];var masses=new float[controls.Length];
            int Index(int x,int z)=>z*side+x;
            for(int z=0;z<side;z++)for(int x=0;x<side;x++)
            {int i=Index(x,z);controls[i]=anchor+new Vector3(Mathf.Lerp(-radiusX,radiusX,(float)x/(side-1)),0,Mathf.Lerp(-radiusZ,radiusZ,(float)z/(side-1)));masses[i]=x==0||z==0||x==side-1||z==side-1?0:inverseMass;}
            var edges=new List<TissueMotion.Edge>();
            void Edge(int a,int b){edges.Add(new TissueMotion.Edge(a,b,Vector3.Distance(controls[a],controls[b]),compliance,strainStiffening));}
            int support=baseCount;float height=radiusX*supportHeightFraction;if(!Finite(height)||height<=0)throw new ArgumentException("Invalid skin support height");
            for(int z=1;z<side-1;z++)for(int x=1;x<side-1;x++)
            {int i=Index(x,z),up=support++,down=support++;controls[up]=controls[i]+Vector3.up*height;controls[down]=controls[i]-Vector3.up*height;Edge(i,up);Edge(i,down);}
            for(int z=0;z<side;z++)for(int x=0;x<side;x++)
            {if(x+1<side)Edge(Index(x,z),Index(x+1,z));if(z+1<side)Edge(Index(x,z),Index(x,z+1));if(x+1<side&&z+1<side){Edge(Index(x,z),Index(x+1,z+1));Edge(Index(x+1,z),Index(x,z+1));}}
            motion=new TissueMotion(controls,masses,edges.ToArray());current=new Vector3[controls.Length];
            embedding=new TissueSkinGridEmbedding(controls.Length,vertices,anchor,radiusX,radiusZ,side,compliantGrab);vertexCount=vertices.Length;
        }
        public void Grab(Vector3 displacement)
        {if(!Finite(displacement))throw new ArgumentException("Nonfinite pull");motion.Grab(center,controls[center]+Vector3.ClampMagnitude(displacement,maximum),grabCompliance);AtLimit=displacement.sqrMagnitude>maximum*maximum;if(!held)recoveryElapsed=0;held=true;}
        // Last grab asked for more than the displacement bound (haptic Tension).
        internal bool AtLimit {get;private set;}
        public void Release(){motion.Release(center);held=false;AtLimit=false;recoveryElapsed=0;}
        public void Reset(){motion.Reset();held=false;recoveryElapsed=0;}
        public Vector3[] Step(float dt)=>StepInternal(dt,false);
        internal Vector3[] StepReusable(float dt)=>StepInternal(dt,true);
        Vector3[] StepInternal(float dt,bool reuse)
        {
            if(!Finite(dt)||dt<=0)throw new ArgumentException("Invalid skin step");
            RecoveryAdvanced=0;
            double elapsed=recoveryElapsed+dt;int steps=(int)Math.Min(MaxRecoveryStepsPerCall,Math.Floor(elapsed/fixedStep));LastStepCount=steps;for(int i=0;i<steps;i++)motion.StepWithRecovery(fixedStep,iterations,Vector3.zero,damping,false,!held);recoveryElapsed=elapsed-steps*(double)fixedStep;if(!held)RecoveryAdvanced=steps*fixedStep;
            for(int i=0;i<current.Length;i++)current[i]=motion.Position(i);if(!reuse)return embedding.Offsets(controls,current,parallelChunks);if(reusableOffsets==null)reusableOffsets=new Vector3[vertexCount];embedding.OffsetsInto(controls,current,parallelChunks,reusableOffsets);return reusableOffsets;
        }
    }
}
