using System;
using System.Collections.Generic;
using UnityEngine;

namespace VetLabXR.Redesign.Spatial
{
    // Source affine FK preserves original logical parents. Renderer proxies avoid float parent accumulation.
    // Controls are actual Unity local transforms; recorded source poses are initialization/QA, never learner credit.
    public sealed class SourceMetricFkRig : MonoBehaviour
    {
        [SerializeField] private Transform[] controls, skinBones;
        [SerializeField] private int[] parents;
        [SerializeField] private double[] sourceLocalMatrices;
        [SerializeField] private Vector3[] referencePositions, referenceScales;
        [SerializeField] private Quaternion[] referenceRotations;
        private int[] order;
        public int BoneCount => controls == null ? 0 : controls.Length;
        public Transform Control(int index) => controls[index];
        public Transform SkinBone(int index) => skinBones[index];
        public int Parent(int index) => parents[index];
        public void Configure(Transform[] controlBones, Transform[] rendererBones, int[] parentIndices)
        {
            if(controlBones==null||rendererBones==null||parentIndices==null||controlBones.Length==0||rendererBones.Length!=controlBones.Length||parentIndices.Length!=controlBones.Length)
                throw new ArgumentException("Exact logical control/render bone inventory required.");
            controls=(Transform[])controlBones.Clone();skinBones=(Transform[])rendererBones.Clone();parents=(int[])parentIndices.Clone();
            var seen=new HashSet<Transform>();
            for(int i=0;i<controls.Length;i++)
            {
                if(controls[i]==null||skinBones[i]==null||!seen.Add(controls[i])||!seen.Add(skinBones[i])||parents[i]<-1||parents[i]>=controls.Length||parents[i]==i)
                    throw new ArgumentException("Distinct bones and valid original parent indices required.");
                var expected=parents[i]<0?transform:controls[parents[i]];
                if(controls[i].parent!=expected||skinBones[i].parent!=transform)throw new ArgumentException("Original control hierarchy and flat renderer proxies required.");
            }
            BuildOrder();
        }
        public void SetSourcePose(double[] localMatrices,Vector3[] positions,Quaternion[] rotations,Vector3[] scales)
        {
            if(localMatrices==null||localMatrices.Length!=BoneCount*16||positions.Length!=BoneCount||rotations.Length!=BoneCount||scales.Length!=BoneCount)throw new ArgumentException("Exact metric pose inventory required.");
            foreach(double value in localMatrices)if(double.IsNaN(value)||double.IsInfinity(value))throw new ArgumentException("Finite native local matrices required.");
            sourceLocalMatrices=(double[])localMatrices.Clone();referencePositions=new Vector3[BoneCount];referenceRotations=new Quaternion[BoneCount];referenceScales=new Vector3[BoneCount];
            for(int i=0;i<BoneCount;i++)
            {
                if(!Finite(positions[i])||!Finite(scales[i])||scales[i].x<=0||scales[i].y<=0||scales[i].z<=0)throw new ArgumentException("Finite positive control pose required.");
                controls[i].localPosition=positions[i];controls[i].localRotation=rotations[i];controls[i].localScale=scales[i];
                referencePositions[i]=controls[i].localPosition;referenceRotations[i]=controls[i].localRotation;referenceScales[i]=controls[i].localScale;
            }
            Evaluate();
        }
        public void Evaluate()
        {
            if(sourceLocalMatrices==null||sourceLocalMatrices.Length!=BoneCount*16)throw new InvalidOperationException("Pinned source pose not initialized.");
            if(transform.lossyScale!=Vector3.one)throw new InvalidOperationException("Metre rig root must retain unit world scale.");
            if(order==null)BuildOrder();
            var world=new double[BoneCount][];var root=FromMatrix(transform.localToWorldMatrix);
            foreach(int i in order)
            {
                var local=new double[16];Array.Copy(sourceLocalMatrices,i*16,local,0,16);
                var bone=controls[i];
                if(!Finite(bone.localPosition)||!Finite(bone.localScale)||bone.localScale.x<=0||bone.localScale.y<=0||bone.localScale.z<=0)throw new InvalidOperationException("Finite positive learner control required.");
                if(!bone.localPosition.Equals(referencePositions[i])||!bone.localRotation.Equals(referenceRotations[i])||!bone.localScale.Equals(referenceScales[i]))
                {
                    var baseline=FromMatrix(Matrix4x4.TRS(referencePositions[i],referenceRotations[i],referenceScales[i]));
                    var current=FromMatrix(Matrix4x4.TRS(bone.localPosition,bone.localRotation,bone.localScale));
                    local=Multiply(local,Multiply(InverseAffine(baseline),current));
                }
                world[i]=Multiply(parents[i]<0?root:world[parents[i]],local);
                var matrix=ToMatrix(world[i]);
                if(matrix.determinant<=0)throw new InvalidOperationException("Positive renderer proxy frame required.");
                Vector3 x=matrix.GetColumn(0),y=matrix.GetColumn(1),z=matrix.GetColumn(2),position=matrix.GetColumn(3);
                skinBones[i].SetPositionAndRotation(position,Quaternion.LookRotation(z.normalized,y.normalized));
                skinBones[i].localScale=new Vector3(x.magnitude,y.magnitude,z.magnitude);
            }
        }
        private void LateUpdate(){if(sourceLocalMatrices!=null&&sourceLocalMatrices.Length==BoneCount*16)Evaluate();}
        private void BuildOrder()
        {
            var result=new List<int>();var marks=new byte[BoneCount];
            Action<int> visit=null;visit=i=>{if(marks[i]==1)throw new ArgumentException("Acyclic original hierarchy required.");if(marks[i]==2)return;marks[i]=1;if(parents[i]>=0)visit(parents[i]);marks[i]=2;result.Add(i);};
            for(int i=0;i<BoneCount;i++)visit(i);order=result.ToArray();
        }
        private static bool Finite(Vector3 value)=>!float.IsNaN(value.x)&&!float.IsNaN(value.y)&&!float.IsNaN(value.z)&&!float.IsInfinity(value.x)&&!float.IsInfinity(value.y)&&!float.IsInfinity(value.z);
        private static double[] FromMatrix(Matrix4x4 matrix){var result=new double[16];for(int r=0;r<4;r++)for(int c=0;c<4;c++)result[r*4+c]=matrix[r,c];return result;}
        private static Matrix4x4 ToMatrix(double[] values){var result=new Matrix4x4();for(int r=0;r<4;r++)for(int c=0;c<4;c++)result[r,c]=(float)values[r*4+c];return result;}
        private static double[] Multiply(double[] a,double[] b){var result=new double[16];for(int r=0;r<4;r++)for(int c=0;c<4;c++)for(int k=0;k<4;k++)result[r*4+c]+=a[r*4+k]*b[k*4+c];return result;}
        private static double[] InverseAffine(double[] a)
        {
            double determinant=a[0]*(a[5]*a[10]-a[6]*a[9])-a[1]*(a[4]*a[10]-a[6]*a[8])+a[2]*(a[4]*a[9]-a[5]*a[8]);
            if(determinant==0||double.IsNaN(determinant)||double.IsInfinity(determinant))throw new InvalidOperationException("Invertible control TRS required.");
            var b=new double[16];b[0]=(a[5]*a[10]-a[6]*a[9])/determinant;b[1]=(a[2]*a[9]-a[1]*a[10])/determinant;b[2]=(a[1]*a[6]-a[2]*a[5])/determinant;
            b[4]=(a[6]*a[8]-a[4]*a[10])/determinant;b[5]=(a[0]*a[10]-a[2]*a[8])/determinant;b[6]=(a[2]*a[4]-a[0]*a[6])/determinant;
            b[8]=(a[4]*a[9]-a[5]*a[8])/determinant;b[9]=(a[1]*a[8]-a[0]*a[9])/determinant;b[10]=(a[0]*a[5]-a[1]*a[4])/determinant;
            for(int r=0;r<3;r++)b[r*4+3]=-(b[r*4]*a[3]+b[r*4+1]*a[7]+b[r*4+2]*a[11]);b[15]=1;return b;
        }
    }
}
