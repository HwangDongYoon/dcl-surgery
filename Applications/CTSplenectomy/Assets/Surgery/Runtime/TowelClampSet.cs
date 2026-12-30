using System;
using UnityEngine;

namespace DCL.Surgery
{
    // Authored Backhaus towel clamps for the stage 4 overlap corners. Pose only: no grip force, puncture or fabric mechanics.
    public sealed class TowelClampSet
    {
        readonly Transform[] clamps=new Transform[4],tips=new Transform[4];
        readonly Transform[,] jaws=new Transform[4,2];
        readonly Quaternion[,] rest=new Quaternion[4,2];
        readonly Func<int,Vector3> corner,staging;readonly Func<float,float,float> cloth,skin,drawnCloth;
        readonly float openDegrees,tiltDegrees,hover,openSign;
        public TowelClampSet(Transform parent,Material steel,Func<int,Vector3> corner,Func<int,Vector3> staging,Func<float,float,float> cloth,Func<float,float,float> skin,Func<float,float,float> drawnCloth,float openDegrees,float tiltDegrees,float hover)
        {
            if(!float.IsFinite(openDegrees)||openDegrees<=0||!float.IsFinite(tiltDegrees)||tiltDegrees<=0||tiltDegrees>=90||!float.IsFinite(hover)||hover<0)throw new ArgumentException("Invalid towel clamp pose");
            var source=Resources.Load<GameObject>("ProcedureTools/towel_clamp");if(!source)throw new InvalidOperationException("Towel clamp asset missing");
            this.corner=corner;this.staging=staging;this.cloth=cloth;this.skin=skin;this.drawnCloth=drawnCloth;this.openDegrees=openDegrees;this.tiltDegrees=tiltDegrees;this.hover=hover;
            for(int k=0;k<4;k++)
            {
                var clamp=UnityEngine.Object.Instantiate(source,parent,false);clamp.name="Towel clamp "+k;clamps[k]=clamp.transform;
                foreach(var t in clamp.GetComponentsInChildren<Transform>(true)){if(t.name=="WorkingTip")tips[k]=t;if(t.name=="JawA")jaws[k,0]=t;if(t.name=="JawB")jaws[k,1]=t;}
                if(!tips[k]||!jaws[k,0]||!jaws[k,1])throw new InvalidOperationException("Towel clamp tip or jaws missing");
                for(int j=0;j<2;j++)rest[k,j]=jaws[k,j].localRotation;
                foreach(var r in clamp.GetComponentsInChildren<Renderer>(true))r.sharedMaterial=steel;
            }
            // The authored rest pose is closed; open by the jaw rotation sign that separates the tine tips.
            openSign=TineGap(1)>=TineGap(-1)?1:-1;
            foreach(var clamp in clamps)clamp.gameObject.SetActive(false);
        }
        float TineGap(float sign)
        {
            SetOpen(0,sign*openDegrees);float gap=(Tine(jaws[0,0])-Tine(jaws[0,1])).magnitude;SetOpen(0,0);return gap;
        }
        static Vector3 Tine(Transform jaw){foreach(var r in jaw.GetComponentsInChildren<Renderer>(true))if(r.name.StartsWith("TowelClampTine",StringComparison.Ordinal))return r.bounds.center;throw new InvalidOperationException("Towel clamp tine missing");}
        void SetOpen(int k,float degrees){jaws[k,0].localRotation=Quaternion.AngleAxis(degrees,Vector3.up)*rest[k,0];jaws[k,1].localRotation=Quaternion.AngleAxis(-degrees,Vector3.up)*rest[k,1];}
        // A clamp nobody has touched lies on the drawn cloth, both rings down, its tips at the place it is taken from. The three supports are the
        // tips and the two finger rings; whatever cloth stands higher under the rest of the clamp lifts it.
        readonly (Vector3 at,Quaternion turn)?[] lying=new (Vector3,Quaternion)?[4];
        (Vector3 at,Quaternion turn) Lying(int k,Vector3 s,Vector3 outward)
        {
            if(lying[k].HasValue)return lying[k].Value;
            var clamp=clamps[k];clamp.SetPositionAndRotation(Vector3.zero,Quaternion.identity);
            var points=new System.Collections.Generic.List<Vector3>();float length=0,half=0;
            foreach(var f in clamp.GetComponentsInChildren<MeshFilter>(true))foreach(var v in f.sharedMesh.vertices){var p=f.transform.TransformPoint(v)-tips[k].position;points.Add(p);length=Mathf.Max(length,p.z);half=Mathf.Max(half,Mathf.Abs(p.x));}
            Vector3 On(Vector3 p){p.y=drawnCloth(p.x,p.z);if(!float.IsFinite(p.y))p.y=cloth(p.x,p.z);return p;}
            Vector3 tip=On(s);var turn=Quaternion.identity;float lift=float.PositiveInfinity;
            // On the round belly a clamp pointing straight out would rest on its middle with both ends in the air: it is turned about its tips to
            // where it lies lowest, and stays pointing out unless that gains a millimetre.
            foreach(float yaw in new[]{0f,-20,20,-40,40,-60,60})
            {
                var way=Quaternion.AngleAxis(yaw,Vector3.up)*outward;var side=Vector3.Cross(Vector3.up,way);Vector3 left=On(s+way*length-side*half),right=On(s+way*length+side*half);
                var axis=((left+right)/2-tip).normalized;var lie=Quaternion.LookRotation(axis,Vector3.Cross(axis,right-left));
                float high=float.NegativeInfinity;foreach(var p in points){var q=tip+lie*p;high=Mathf.Max(high,On(q).y-q.y);}
                if(high<lift-.001f){lift=high;turn=lie;}
            }
            lying[k]=(tip+Vector3.up*lift,turn);return lying[k].Value;
        }
        internal bool Visible(int k)=>clamps[k].gameObject.activeSelf;
        // state[4+k] is pick-and-place progress; 1 means closed on both drapes and the skin at the corner.
        public void Apply(bool visible,float[] state,bool packetAbove=false)
        {
            bool quarters=state[0]>=1&&state[1]>=1&&state[2]>=1&&state[3]>=1;
            bool placed=quarters&&(state[8]>0||state[4]>=1&&state[5]>=1&&state[6]>=1&&state[7]>=1);
            for(int k=0;k<4;k++)
            {
                // ponytail: clamps hide once the folded full drape lies on them instead of tenting it; model the tent if the full drape needs clamp bumps.
                bool show=visible&&quarters&&(!placed||packetAbove);clamps[k].gameObject.SetActive(show);if(!show)continue;
                float p=Mathf.Clamp01(state[4+k]);Vector3 c=corner(k),s=staging(k);
                var outward=new Vector3(s.x-c.x,0,s.z-c.z).normalized;var axis=(outward*Mathf.Cos(tiltDegrees*Mathf.Deg2Rad)+Vector3.up*Mathf.Sin(tiltDegrees*Mathf.Deg2Rad)).normalized;
                var turn=Quaternion.LookRotation(axis,Vector3.Cross(Vector3.up,outward));
                var target=p>=1?new Vector3(c.x,skin(c.x,c.z),c.z):Vector3.Lerp(new Vector3(s.x,cloth(s.x,s.z)+hover,s.z),new Vector3(c.x,cloth(c.x,c.z)+hover,c.z),p);
                if(!float.IsFinite(target.y))target.y=cloth(c.x,c.z);
                SetOpen(k,p>=1?0:openSign*openDegrees);
                // Picked up from where it lies: it rises to the carried pose along the way, most of it at the start.
                if(p<1){var (at,flat)=Lying(k,s,outward);float up=p*(2-p);turn=Quaternion.Slerp(flat,turn,up);target.y=Mathf.Lerp(at.y,target.y,up);}
                clamps[k].rotation=turn;
                // From the same start every time: added to the last place, the rounding differed from one call to the next.
                clamps[k].localPosition=Vector3.zero;clamps[k].position+=target-tips[k].position;
            }
        }
    }
}
