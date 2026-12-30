using System;
using System.Collections.Generic;
using UnityEngine;

namespace DCL.Surgery
{
    // Cotton limb ties for tied dorsal recumbency: a band around each carpus/tarsus anchor of the patient prefab and a sagging rope that runs over
    // the tabletop edge and is wound on the near end of the table's side rail. Visual only; the ties do not constrain the patient.
    public sealed class LimbTies
    {
        readonly List<GameObject> parts=new List<GameObject>();
        public int Count=>parts.Count/4;
        // Anchors come from the active PatientPose (patient rest frame); a pose without ties builds nothing.
        public LimbTies(Transform parent,Transform patient,LimbPoseSolver.Tie[] anchors,Bounds table,Bounds[] rails,Material cotton,float bandThickness,float ropeRadius,float sag,float railInset,float freeEnd,float lay,float groove,float sink)
        {
            if(!float.IsFinite(bandThickness)||bandThickness<=0||!float.IsFinite(ropeRadius)||ropeRadius<=0||!float.IsFinite(sag)||sag<0||!float.IsFinite(railInset)||railInset<0||!float.IsFinite(freeEnd)||freeEnd<0||!float.IsFinite(lay)||lay<=0||!float.IsFinite(groove)||groove<0||groove>1||!float.IsFinite(sink)||sink<0||sink>=bandThickness)throw new ArgumentException("Invalid limb tie dimensions");
            if(anchors.Length!=0&&anchors.Length!=4)throw new InvalidOperationException("Four limb tie anchors required");
            if(anchors.Length>0&&rails.Length!=2)throw new InvalidOperationException("Two table side rails required");
            if(anchors.Length>0)cotton.mainTexture=Strands(groove);
            foreach(var anchor in anchors)
            {
                // Two snug wraps whose inner face rests on the skin: along the measured outline of the limb when the patient brings one
                // (rope_fit.py), else round the ring's radius. A round ring stood off the flat sides of an oval limb (#212 N83).
                var centre=patient.TransformPoint(anchor.centre);var axis=patient.TransformDirection(anchor.axis).normalized;float radius=anchor.radius*patient.lossyScale.x+bandThickness*0.5f-sink;
                var first=Outline(patient,anchor.ring,0,centre-axis*bandThickness*0.5f,axis,radius,bandThickness*0.5f-sink);var second=Outline(patient,anchor.ring,1,centre+axis*bandThickness*0.5f,axis,radius,bandThickness*0.5f-sink);
                parts.Add(Part(parent,"LimbTie "+anchor.name+" band",Band(first,axis,bandThickness,lay),cotton));
                parts.Add(Part(parent,"LimbTie "+anchor.name+" band wrap",Band(second,axis,bandThickness,lay),cotton));
                float side=Mathf.Sign(centre.x-table.center.x);
                var rail=rails[0].center.x*side>rails[1].center.x*side?rails[0]:rails[1];
                var edge=new Vector3(table.center.x+side*(table.extents.x-2*ropeRadius),table.max.y,anchor.fore?rail.max.z-railInset:rail.min.z+railInset);
                var toEdge=Vector3.ProjectOnPlane(edge-centre,axis).normalized;var start=first[0];foreach(var q in first)if(Vector3.Dot(q-centre,toEdge)>Vector3.Dot(start-centre,toEdge))start=q;
                parts.Add(Part(parent,"LimbTie "+anchor.name+" rope",Rope(start,edge,table,rail,side,anchor.fore?-1:1,sag,ropeRadius,freeEnd,lay),cotton));
                parts.Add(Part(parent,"LimbTie "+anchor.name+" knot",Knot(start,Vector3.ProjectOnPlane(start-centre,axis).normalized,axis,ropeRadius,lay),cotton));
            }
        }
        // World-space points of the ties: they stand out of the coat, so cloth laid over a limb rests on them. A rope is a taut line from
        // the band to the table edge; cloth that hangs from the paw over it rests on it too (golden, cranial quarter drape, 2026-12-24).
        // A rope's rings lie up to some centimetres apart, so points are added between them: the cloth grid would drop through the gaps.
        public Vector3[] Points()
        {
            const int section=RopeSides+1,between=8;var points=new List<Vector3>();
            foreach(var part in parts)
            {
                var m=part.transform.localToWorldMatrix;var v=part.GetComponent<MeshFilter>().sharedMesh.vertices;bool rope=part.name.EndsWith("rope");
                for(int i=0;i<v.Length;i++){var p=m.MultiplyPoint3x4(v[i]);points.Add(p);if(rope&&i+section<v.Length){var q=m.MultiplyPoint3x4(v[i+section]);for(int k=1;k<between;k++)points.Add(Vector3.Lerp(p,q,(float)k/between));}}
            }
            return points.ToArray();
        }
        public void Dispose(){foreach(var part in parts)if(part!=null){var mesh=part.GetComponent<MeshFilter>().sharedMesh;if(Application.isPlaying){UnityEngine.Object.Destroy(mesh);UnityEngine.Object.Destroy(part);}else{UnityEngine.Object.DestroyImmediate(mesh);UnityEngine.Object.DestroyImmediate(part);}}parts.Clear();}
        public void Apply(bool visible){foreach(var part in parts)part.SetActive(visible);}
        public bool Shown=>parts.Count>0&&parts[0].activeSelf;
        static GameObject Part(Transform parent,string name,Mesh mesh,Material material)
        {var go=new GameObject(name);go.transform.SetParent(parent,true);go.AddComponent<MeshFilter>().sharedMesh=mesh;var r=go.AddComponent<MeshRenderer>();r.sharedMaterial=material;r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.On;return go;}
        const int Around=48,RopeSides=6;
        // Three strands twisted together, once across the tile and once along it: bright on the strands, dark in the grooves (tie.groove_shade).
        static Texture2D Strands(float groove)
        {
            const int size=64;var tile=new Texture2D(size,size,TextureFormat.RGBA32,true){name="Laid rope",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=4};
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){float a=Mathf.Lerp(groove,1,Mathf.Sqrt(Mathf.Abs(Mathf.Sin(3*Mathf.PI*(x+y)/size))));tile.SetPixel(x,y,new Color(a,a,a,1));}
            tile.Apply(true,true);return tile;
        }
        // Centre line of one wrap in world space, half a band above the skin.
        static Vector3[] Outline(Transform patient,Vector3[] ring,int wrap,Vector3 centre,Vector3 axis,float radius,float lift)
        {
            var line=new Vector3[Around];
            if(ring!=null)
            {
                if(ring.Length!=2*Around)throw new ArgumentException("A limb outline needs two wraps of "+Around+" points");
                var middle=Vector3.zero;for(int i=0;i<Around;i++){line[i]=patient.TransformPoint(ring[wrap*Around+i]);middle+=line[i]/Around;}
                for(int i=0;i<Around;i++)line[i]+=Vector3.ProjectOnPlane(line[i]-middle,axis).normalized*lift;
                return line;
            }
            return Circle(centre,axis,radius);
        }
        static Vector3[] Circle(Vector3 centre,Vector3 axis,float radius)
        {
            var line=new Vector3[Around];var u=Vector3.Cross(axis,Mathf.Abs(axis.y)<0.9f?Vector3.up:Vector3.right).normalized;var v=Vector3.Cross(axis,u);
            for(int i=0;i<Around;i++){float a=i*2*Mathf.PI/Around;line[i]=centre+(Mathf.Cos(a)*u+Mathf.Sin(a)*v)*radius;}
            return line;
        }
        // World-space band: a closed tube, as thick as the band, along a line that runs round the axis counter-clockwise.
        static Mesh Band(Vector3[] line,Vector3 axis,float tube,float lay)
        {
            const int section=8;int around=line.Length;var along=new float[around+1];for(int i=0;i<around;i++)along[i+1]=along[i]+Vector3.Distance(line[i],line[(i+1)%around]);
            float turns=Mathf.Max(1,Mathf.Round(along[around]/lay))/along[around];
            var vertices=new Vector3[(around+1)*(section+1)];var normals=new Vector3[vertices.Length];var uv=new Vector2[vertices.Length];var triangles=new List<int>();
            for(int i=0;i<=around;i++)for(int j=0;j<=section;j++)
            {
                float b=j*2*Mathf.PI/section;var radial=Vector3.Cross(line[(i+1)%around]-line[(i+around-1)%around],axis).normalized;var n=Mathf.Cos(b)*radial+Mathf.Sin(b)*axis;
                int a=i*(section+1)+j,next=a+section+1;vertices[a]=line[i%around]+n*tube*0.5f;normals[a]=n;uv[a]=new Vector2(j/(float)section,along[i]*turns);
                if(i<around&&j<section)triangles.AddRange(new[]{a,next,next+1,a,next+1,a+1});
            }
            var mesh=new Mesh{name="Limb tie band"};mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uv;mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();return mesh;
        }
        // The overhand knot that ties the rope to the wraps, drawn tight on their outside, and its short free end. A plain ring round the rope showed no
        // knot and the rope's open end beside it (N323).
        static Mesh Knot(Vector3 at,Vector3 outward,Vector3 axis,float radius,float lay)
        {
            const int free=8;const float tail=9; // free end in rope radii
            var path=new List<Vector3>();Overhand(path,at,outward,axis,radius);
            var from=path[path.Count-1];var go=(from-path[path.Count-2]).normalized;
            for(int i=1;i<=free;i++){float t=i/(float)free;path.Add(from+radius*tail*(go*(t*(1-0.4f*t))+outward*(0.25f*t)+Vector3.down*(0.45f*t*t)));}
            path.Add(path[path.Count-1]);
            return Tube(path,radius,"Limb tie knot",8,lay);
        }
        // One overhand knot about a point; the rope enters and leaves it along the axis.
        static void Overhand(List<Vector3> path,Vector3 at,Vector3 outward,Vector3 axis,float radius)
        {
            const int steps=72;const float flat=0.8f;var across=Vector3.Cross(outward,axis); // height of the knot against its width
            for(int i=0;i<=steps;i++){float t=i*2*Mathf.PI/steps;path.Add(at+radius*(outward*(0.8f-flat*Mathf.Sin(3*t))+0.95f*(axis*(Mathf.Sin(t)+2*Mathf.Sin(2*t))+across*(Mathf.Cos(t)-2*Mathf.Cos(2*t)))));}
        }
        // World-space rope: a quadratic sag curve from the band to the table edge, resting on the tabletop where the sag would take it below (with
        // the Pharaoh hind paws splayed past the table sides, #298, the sag ran inside the table and hid the rope), then over the rounded edge,
        // two turns round the side rail and a free end that keeps some of its bend and stops in a knot. A taut rope keeps its slant over an edge: it crosses where the straight line from the
        // limb to the rail does once the drop is folded up into the plane of the tabletop. It used to turn at one point there (N404).
        static Mesh Rope(Vector3 a,Vector3 b,Bounds table,Bounds rail,float side,float along,float sag,float radius,float freeEnd,float lay)
        {
            const int steps=24,edgeSteps=8,quarter=4,quarters=9;var path=new List<Vector3>();float top=table.max.y,railZ=b.z,over=Mathf.Max(0,side*(b.x-a.x)),drop=Mathf.Max(radius,top-rail.max.y);b.z=Mathf.Lerp(a.z,railZ,over/(over+drop));var mid=(a+b)*0.5f+Vector3.down*sag*Vector3.Distance(a,b);
            for(int i=0;i<=steps;i++){float t=i/(float)steps;var p=(1-t)*(1-t)*a+2*(1-t)*t*mid+t*t*b;p.y=Mathf.Max(p.y,Mathf.Min(top,Mathf.Lerp(a.y,b.y,t))+radius);path.Add(p);}
            for(int i=1;i<=edgeSteps;i++){float c=i*Mathf.PI*0.5f/edgeSteps;path.Add(new Vector3(b.x+side*3*radius*Mathf.Sin(c),table.center.y+(table.extents.y+radius)*Mathf.Cos(c),0));}
            // Clockwise seen with the outer side to the right: down the outer face, under the rail and up its inner face. The first corner is met on the slant from the edge.
            float corner=3*radius,x=rail.extents.x+radius-corner,y=rail.extents.y+radius-corner;
            for(int k=1;k<quarters*(quarter+1);k++)
            {
                int q=k/(quarter+1);float turn=(q+(k%(quarter+1))/(float)quarter)*Mathf.PI*0.5f;int at=q%4;
                path.Add(new Vector3(rail.center.x+side*((at<2?x:-x)+corner*Mathf.Sin(turn)),rail.center.y+(at==0||at==3?y:-y)+corner*Mathf.Cos(turn),railZ+along*turn/(2*Mathf.PI)*2.1f*radius));
            }
            // The drop from the edge to the first corner of the rail: along the table evenly with the length run.
            int first=steps+1,last=steps+edgeSteps;float run=0,whole=0;for(int i=first;i<=last+1;i++)whole+=Vector2.Distance(path[i-1],path[i]);
            for(int i=first;i<=last;i++){run+=Vector2.Distance(path[i-1],path[i]);var p=path[i];p.z=Mathf.Lerp(b.z,railZ,run/whole);path[i]=p;}
            // Four straight ends of one length looked like rods (N418): each leg's end has its own length and lean.
            const int bends=10;const float tail=5;var from=path[path.Count-1];var outward=Vector3.right*side;float own=(along>0?1.5f:1)+0.35f*side,length=freeEnd*own,lean=along*(0.75f-0.5f*own);
            for(int i=1;i<=bends;i++){float t=i/(float)bends;path.Add(from+length*(Vector3.down*(t-0.1f*t*t)+Vector3.forward*(lean*t*(1-0.3f*t)*2)+outward*(0.3f*t*t)));}
            var axis=(path[path.Count-1]-path[path.Count-2]).normalized;outward=Vector3.ProjectOnPlane(outward,axis).normalized;from=path[path.Count-1];
            Overhand(path,from-radius*(0.8f*outward-0.95f*Vector3.Cross(outward,axis)),outward,axis,radius);
            for(int i=1;i<=3;i++)path.Add(from+radius*tail*i/3f*(axis+outward*(0.1f*i)));path.Add(path[path.Count-1]);
            return Tube(path,radius,"Limb tie rope",RopeSides,lay);
        }
        // A tube along a line; it closes to a point where the last two points are the same.
        static Mesh Tube(List<Vector3> path,float radius,string name,int section,float lay)
        {
            int row=section+1;var vertices=new Vector3[path.Count*row];var normals=new Vector3[vertices.Length];var uv=new Vector2[vertices.Length];var triangles=new List<int>();var u=Vector3.zero;float along=0;
            for(int i=0;i<path.Count;i++)
            {
                var tangent=(path[Mathf.Min(path.Count-1,i+1)]-path[Mathf.Max(0,i-1)]).normalized;if(i>0)along+=Vector3.Distance(path[i],path[i-1]);
                u=Vector3.ProjectOnPlane(i==0?Vector3.Cross(tangent,Mathf.Abs(tangent.y)<0.9f?Vector3.up:Vector3.right):u,tangent).normalized;var v=Vector3.Cross(tangent,u);
                for(int j=0;j<row;j++){float c=j*2*Mathf.PI/section;var n=Mathf.Cos(c)*u+Mathf.Sin(c)*v;int a=i*row+j;vertices[a]=path[i]+(i<path.Count-1?n*radius:Vector3.zero);normals[a]=n;uv[a]=new Vector2(j/(float)section,along/lay);if(i<path.Count-1&&j<section)triangles.AddRange(new[]{a,a+row+1,a+row,a,a+1,a+row+1});}
            }
            var mesh=new Mesh{name=name};mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uv;mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();return mesh;
        }
    }
}
