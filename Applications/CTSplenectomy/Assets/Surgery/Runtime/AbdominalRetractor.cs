using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Balfour abdominal retractor in the opened laparotomy: two bars across the drape cranial to the cut, an arm and a wire side blade on each
    // wound edge, and a centre blade in the cranial corner. Display only: no collider, no force on the wound. The wound keeps its width; the
    // side blades are laid on the edge that is drawn (WoundOutline). Coordinates: x lateral, z cranial, from the centre of the cut.
    public sealed class AbdominalRetractor
    {
        readonly GameObject host;
        readonly List<Vector3> v=new List<Vector3>();readonly List<int> t=new List<int>();
        const int Sides=32;
        // rest: height of what the frame lies on (drape, or skin inside the drape window). skin: height of the skin at the cut.
        public AbdominalRetractor(Transform parent,Material steel,Material wire,float fieldZ,Func<float,float,float> rest,Func<float,float,float> skin,float halfWidth,float halfLength,
            float barGap,float barSpacing,float barHalfSpan,float barRadius,float armRadius,float armBulge,float bladeZ,float bladeHalfWidth,float bladeDepth,float bladeHook,float bladeRadius,float centreHalfWidth,float centreFlare,float centreDepth,float centreThickness)
        {
            foreach(float size in new[]{halfWidth,halfLength,barGap,barSpacing,barHalfSpan,barRadius,armRadius,armBulge,bladeHalfWidth,bladeDepth,bladeHook,bladeRadius,centreHalfWidth,centreFlare,centreDepth,centreThickness})
                if(!float.IsFinite(size)||size<=0)throw new ArgumentException("Invalid retractor size");
            if(!float.IsFinite(bladeZ)||Mathf.Abs(bladeZ)+bladeHalfWidth>=halfLength)throw new ArgumentException("Retractor side blade lies outside the cut");
            var pull=WoundOutline.Blades;float Edge(float z)=>WoundOutline.HalfWidth(z,halfWidth,halfLength,pull); // the edge as the blades hold it
            // A straight bar lies on the highest point under it.
            float BarHeight(float z){float y=float.NegativeInfinity;for(int i=0;i<=24;i++)y=Mathf.Max(y,rest(Mathf.Lerp(-barHalfSpan,barHalfSpan,i/24f),z));return y+barRadius;}
            float near=halfLength+barGap,far=near+barSpacing,nearY=BarHeight(near),farY=BarHeight(far);
            Tube(new[]{new Vector3(-barHalfSpan,nearY,near),new Vector3(barHalfSpan,nearY,near)},barRadius);
            Tube(new[]{new Vector3(-barHalfSpan,farY,far),new Vector3(barHalfSpan,farY,far)},barRadius);
            var wires=new List<int>(); // the side blades stand in the wound and take its light
            foreach(int side in new[]{-1,1})
            {
                var slope=new Vector3(0,farY-nearY,far-near).normalized;Vector3 a=new Vector3(side*barHalfSpan,nearY,near),b=new Vector3(side*barHalfSpan,farY,far);
                Tube(new[]{a-slope*2*barRadius,b+slope*2*barRadius},barRadius*1.7f);
                float x=Edge(bladeZ)+bladeRadius,top=skin(side*x,bladeZ)+bladeRadius;
                Vector3 p0=a-slope*2*barRadius,p3=new Vector3(side*x,top,bladeZ),p1=p0+new Vector3(side*armBulge,0,-(near-bladeZ)*.55f),p2=p3+new Vector3(side*armBulge,0,(near-bladeZ)*.3f);
                // The arm sags from the straight line until it touches what is under it.
                var arm=new Vector3[25];float sag=float.PositiveInfinity;
                for(int i=0;i<arm.Length;i++)
                {
                    float s=i/(float)(arm.Length-1),u=1-s;var p=u*u*u*p0+3*u*u*s*p1+3*u*s*s*p2+s*s*s*p3;p.y=Mathf.Lerp(p0.y,p3.y,s);arm[i]=p;
                    if(i>1&&i<arm.Length-2)sag=Mathf.Min(sag,(p.y-rest(p.x,p.z)-armRadius)/(4*s*u));
                }
                for(int i=0;i<arm.Length;i++){float s=i/(float)(arm.Length-1);arm[i].y-=sag*4*s*(1-s);}
                Tube(arm,armRadius);
                // Half sunk into the tissue it presses on (N308). Wire loop, closed under the end of the arm, where its joint is hidden: along the skin edge, over it, down the wall, along the underside of the wall and up again.
                Vector3 Skin(float z){float e=side*(Edge(z)+bladeRadius);return new Vector3(e,skin(e,z),z);}
                Vector3 Wall(float z,float depth,float under=0){float e=side*Edge(z);return new Vector3(e+side*under,skin(e,z)-depth,z);}
                float z0=bladeZ-bladeHalfWidth,z1=bladeZ+bladeHalfWidth,inset=bladeHalfWidth*.25f;
                int wireStart=t.Count;Tube(Smooth(new[]{Skin(bladeZ),Skin(z1-inset),Wall(z1,bladeDepth*.2f),Wall(z1,bladeDepth*.8f),Wall(z1-inset,bladeDepth,bladeHook),Wall(bladeZ,bladeDepth,bladeHook),Wall(z0+inset,bladeDepth,bladeHook),Wall(z0,bladeDepth*.8f),Wall(z0,bladeDepth*.2f),Skin(z0+inset),Skin(bladeZ)},8),bladeRadius);
                wires.AddRange(t.GetRange(wireStart,t.Count-wireStart));t.RemoveRange(wireStart,t.Count-wireStart);
                // The arm ends in a sleeve round the wire, drawn in at both ends: before, its flat cut end sat on the wire (N631).
                Turned(p3,(Skin(z1-inset)-Skin(z0+inset)).normalized,new[]{new Vector2(-3.6f,.95f),new Vector2(-3.3f,1.25f),new Vector2(-2.8f,1.55f),new Vector2(-2.1f,1.75f),new Vector2(-1.2f,1.8f),new Vector2(1.2f,1.8f),new Vector2(2.1f,1.75f),new Vector2(2.8f,1.55f),new Vector2(3.3f,1.25f),new Vector2(3.6f,.95f)},bladeRadius);
            }
            // Thumb screw of the sliding arm.
            {float x=-barHalfSpan;Tube(new[]{new Vector3(x-barRadius,nearY,near),new Vector3(x-6*barRadius,nearY,near)},barRadius*.6f);Tube(new[]{new Vector3(x-5*barRadius,nearY,near),new Vector3(x-7*barRadius,nearY,near)},barRadius*2);}
            // Centre blade: a flat shaft over the bars and the skin, bent into the cranial corner of the cut and wider below the body wall.
            {
                float over=Mathf.Max(nearY,farY)+barRadius+centreThickness/2,cut=halfLength-1.6f*centreHalfWidth,at=skin(0,cut);
                float Over(float z)=>rest(0,z)+centreThickness*.75f;
                var path=Smooth(new[]{new Vector3(0,over,far+4*barRadius),new Vector3(0,over,near-barRadius),new Vector3(0,Mathf.Lerp(over,Over(halfLength),.6f),Mathf.Lerp(near,halfLength,.6f)),new Vector3(0,Over(halfLength),halfLength),new Vector3(0,at,cut+centreHalfWidth*.35f),new Vector3(0,at-centreDepth*.3f,cut),new Vector3(0,at-centreDepth*.8f,cut-centreHalfWidth*.4f),new Vector3(0,at-centreDepth,cut+centreHalfWidth*.6f)},16);
                var width=new float[path.Length];
                // The blade spreads from the skin down like a fan, and its free end has round corners (N925).
                float round=centreFlare*.45f,left=0;
                for(int i=path.Length-1;i>=0;i--)
                {
                    if(i+1<path.Length)left+=(path[i+1]-path[i]).magnitude;
                    // On the skin between the bars and the cut, never in it: the belly rises there toward the xiphoid.
                    if(path[i].z>halfLength)path[i].y=Mathf.Max(path[i].y,Over(path[i].z));
                    width[i]=Mathf.Lerp(centreHalfWidth,centreFlare,Mathf.SmoothStep(0,1,Mathf.InverseLerp(at+centreDepth*.05f,at-centreDepth*.75f,path[i].y)));
                    if(left<round)width[i]-=round-Mathf.Sqrt(round*round-(round-left)*(round-left));
                }
                Tube(path,centreThickness/2,width);
                // Clamp that holds the shaft on the bars, with its screw and wing nut.
                Tube(new[]{new Vector3(0,over+centreThickness,near-2*barRadius),new Vector3(0,over+centreThickness,far+2*barRadius)},centreThickness,new[]{centreHalfWidth*1.6f,centreHalfWidth*1.6f});
                WingNut(new Vector3(0,over+2*centreThickness,(near+far)/2),barRadius);
            }
            for(int i=0;i<v.Count;i++){var p=v[i];p.z+=fieldZ;v[i]=p;if(!float.IsFinite(p.x+p.y+p.z))throw new InvalidOperationException("Retractor lies outside the patient surface");}
            // How far the bars stand off the drape at their ends and at the middle: they are straight, the chest is round.
            Debug.Log("DCL_RETRACTOR bar-ends-above-drape-mm="+((nearY-barRadius-rest(barHalfSpan,near))*1000).ToString("F1")+","+((nearY-barRadius-rest(-barHalfSpan,near))*1000).ToString("F1")+" middle="+((nearY-barRadius-rest(0,near))*1000).ToString("F1"));
            var mesh=new Mesh{name="Balfour retractor"};mesh.SetVertices(v);mesh.subMeshCount=2;mesh.SetTriangles(t,0);mesh.SetTriangles(wires,1);mesh.RecalculateNormals();mesh.RecalculateBounds();
            host=new GameObject("Balfour retractor");host.transform.SetParent(parent,true);host.layer=LayerMask.NameToLayer("Ignore Raycast");host.AddComponent<MeshFilter>().sharedMesh=mesh;host.AddComponent<MeshRenderer>().sharedMaterials=new[]{steel,wire};host.SetActive(false);
        }
        public void Apply(bool visible)=>host.SetActive(visible);
        // Highest viewport y of the retractor, shown or not: the view of a stage is set before its instruments appear.
        internal float TopIn(Camera view){float top=0;foreach(var p in v){var q=view.WorldToViewportPoint(p);if(q.z>0)top=Mathf.Max(top,q.y);}return top;}
        // Smallest distance, seen from above, between the retractor and the line a-b.
        internal float LevelGap(Vector3 a,Vector3 b)
        {
            Vector2 from=new Vector2(a.x,a.z),run=new Vector2(b.x,b.z)-from;float least=float.PositiveInfinity;
            foreach(var p in v){var d=new Vector2(p.x,p.z)-from;float s=run==Vector2.zero?0:Mathf.Clamp01(Vector2.Dot(d,run)/run.sqrMagnitude);least=Mathf.Min(least,(d-run*s).sqrMagnitude);}
            return Mathf.Sqrt(least);
        }
        // Whether the retractor stands between the eye and a point. For the self-test: display only, so no pointer asks this.
        internal bool Hides(Vector3 eye,Vector3 point)
        {
            if(!host.activeSelf)return false;var d=point-eye;
            for(int i=0;i<t.Count;i+=3)
            {
                Vector3 a=v[t[i]],e=v[t[i+1]]-a,f=v[t[i+2]]-a,h=Vector3.Cross(d,f);float det=Vector3.Dot(e,h);if(det==0)continue;
                var q=eye-a;float x=Vector3.Dot(q,h)/det;if(x<0||x>1)continue;var r=Vector3.Cross(q,e);float y=Vector3.Dot(d,r)/det;if(y<0||x+y>1)continue;
                float along=Vector3.Dot(f,r)/det;if(along>0&&along<1)return true;
            }
            return false;
        }
        // Catmull-Rom through the points.
        static Vector3[] Smooth(Vector3[] p,int steps)
        {
            var o=new List<Vector3>();
            for(int i=0;i+1<p.Length;i++)for(int k=0;k<steps;k++)
            {
                Vector3 a=p[Mathf.Max(i-1,0)],b=p[i],c=p[i+1],d=p[Mathf.Min(i+2,p.Length-1)];float s=k/(float)steps;
                o.Add(.5f*(2*b+(c-a)*s+(2*a-5*b+4*c-d)*s*s+(3*b-a-3*c+d)*s*s*s));
            }
            o.Add(p[p.Length-1]);return o.ToArray();
        }
        static Vector3 Along(Vector3[] p,int i)=>(p[Mathf.Min(i+1,p.Length-1)]-p[Mathf.Max(i-1,0)]).normalized;
        // Round rod with flat ends whose edges are broken (a sharp twelve-sided knob gave the drawing away from close up, N431), or a flat bar with rounded edges where a half width is given; the frame is carried along the path so that it does not twist.
        void Tube(Vector3[] path,float radius,float[] halfWidth=null)
        {
            int last=path.Length-1;float edge=Mathf.Min(.18f*radius,.4f*Mathf.Min((path[1]-path[0]).magnitude,(path[last]-path[last-1]).magnitude));
            var ring=new List<Vector3>(path);ring.Insert(1,path[0]+edge*(path[1]-path[0]).normalized);ring.Insert(ring.Count-1,path[last]+edge*(path[last-1]-path[last]).normalized);
            float Half(int i)=>halfWidth==null?radius:halfWidth[Mathf.Clamp(i-1,0,last)];path=ring.ToArray();
            int start=v.Count;var up=Vector3.ProjectOnPlane(Mathf.Abs(Along(path,0).y)<.9f?Vector3.up:Vector3.right,Along(path,0)).normalized;
            for(int i=0;i<path.Length;i++)
            {
                var d=Along(path,i);up=Vector3.ProjectOnPlane(up,d).normalized;var right=Vector3.Cross(d,up);float off=i==0||i==path.Length-1?edge:0;
                for(int j=0;j<Sides;j++){float a=j*2*Mathf.PI/Sides;float c=Mathf.Cos(a),s=Mathf.Sin(a);if(halfWidth!=null)s=Mathf.Sign(s)*Mathf.Pow(Mathf.Abs(s),.45f);v.Add(path[i]+c*(Half(i)-off)*right+s*(radius-off)*up);}
                if(i>0)for(int j=0;j<Sides;j++){int p=start+(i-1)*Sides+j,q=start+(i-1)*Sides+(j+1)%Sides;t.AddRange(new[]{p,p+Sides,q,q,p+Sides,q+Sides});}
            }
            Cap(start,true);Cap(start+(path.Length-1)*Sides,false);
        }
        // Washer, wing nut and the end of the screw it runs on, standing on foot (N620). r: radius of the bars; no part is wider or higher than the plain cross bar it replaces.
        void WingNut(Vector3 foot,float r)
        {
            Turned(foot,Vector3.up,new[]{new Vector2(0,1.9f),new Vector2(.22f,1.9f),new Vector2(.3f,1.8f),new Vector2(.3f,1.8f),new Vector2(.3f,.7f)},r);
            Turned(foot,Vector3.up,new[]{new Vector2(.3f,1.3f),new Vector2(.4f,1.4f),new Vector2(.7f,1.4f),new Vector2(1.4f,1.1f),new Vector2(1.5f,1),new Vector2(1.5f,1),new Vector2(1.5f,.6f)},r);
            var screw=new List<Vector2>();for(int i=0;i<=24;i++)screw.Add(new Vector2(1.4f+i*.04f,.66f+.06f*Mathf.Cos(i*Mathf.PI/3)));
            screw.Add(new Vector2(2.45f,.5f));screw.Add(new Vector2(2.45f,.5f));screw.Add(new Vector2(2.45f,0));Turned(foot,Vector3.up,screw.ToArray(),r);
            var turn=Quaternion.AngleAxis(28,Vector3.up); // left where the last turn of the hand ended, not square to the bars
            foreach(int side in new[]{-1,1})
            {
                Vector3 At(float x,float y)=>foot+turn*new Vector3(side*x*r,y*r,0);
                Turned(At(2,1.75f)-turn*Vector3.forward*(.3f*r),turn*Vector3.forward,new[]{new Vector2(0,0),new Vector2(0,.72f),new Vector2(.06f,.9f),new Vector2(.18f,.99f),new Vector2(.3f,1),new Vector2(.42f,.99f),new Vector2(.54f,.9f),new Vector2(.6f,.72f),new Vector2(.6f,0)},r);
                Tube(new[]{At(.9f,.95f),At(1.5f,1.3f),At(2,1.75f)},.6f*r,new[]{.42f*r,.32f*r,.26f*r});
            }
        }
        // A turned part: x of the profile is the height along the axis, y the radius, both in units of size. The same point twice makes a sharp edge.
        void Turned(Vector3 foot,Vector3 axis,Vector2[] profile,float size)
        {
            int start=v.Count;var up=Vector3.ProjectOnPlane(Mathf.Abs(axis.y)<.9f?Vector3.up:Vector3.right,axis).normalized;var right=Vector3.Cross(axis,up);
            for(int i=0;i<profile.Length;i++)
            {
                for(int j=0;j<Sides;j++){float a=j*2*Mathf.PI/Sides;v.Add(foot+size*(profile[i].x*axis+profile[i].y*(Mathf.Cos(a)*right+Mathf.Sin(a)*up)));}
                if(i>0&&profile[i]!=profile[i-1])for(int j=0;j<Sides;j++){int p=start+(i-1)*Sides+j,q=start+(i-1)*Sides+(j+1)%Sides;t.AddRange(new[]{p,p+Sides,q,q,p+Sides,q+Sides});}
            }
        }
        void Cap(int ring,bool first)
        {
            int c=v.Count;var centre=Vector3.zero;for(int j=0;j<Sides;j++)centre+=v[ring+j]/Sides;v.Add(centre);for(int j=0;j<Sides;j++)v.Add(v[ring+j]);
            for(int j=0;j<Sides;j++){int p=c+1+j,q=c+1+(j+1)%Sides;t.AddRange(first?new[]{c,p,q}:new[]{c,q,p});}
        }
    }
}
