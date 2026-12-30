using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using DCL.Proposals.SutureSkin;
// Source CPU diagnostic. Uses unchanged exported metre vertices; no Unity upload/OS input/clinical claim.
class SutureExportReplay
{
    sealed class Part {public string name;public Point3[] rest;public int[] triangles;}
    static void Main(string[] args)
    {
        string root=args[0],folder=Path.Combine(root,"Assets/Surgery/EnvironmentAssets/Resources/ExistingScene");
        var profile=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"Assets/Resources/SurgeryProfile.json")));
        var values=profile.RootElement.GetProperty("parameters").EnumerateArray().ToDictionary(v=>v.GetProperty("id").GetString(),v=>v.GetProperty("value").GetSingle());
        float F(string id)=>id=="needle.influence_z"&&args.Length>1?2*(values["suture.z_end"]-values["suture.z_start"])/5:values[id];var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"manifest.json")));
        float field=manifest.RootElement.GetProperty("operative_field_center_unity_m")[2].GetSingle();var parts=new List<Part>();
        foreach(var row in manifest.RootElement.GetProperty("records").EnumerateArray())
        {
            string category=row.GetProperty("category").GetString();if(category!="skin"&&category!="proxy")continue;
            using var reader=new BinaryReader(File.OpenRead(Path.Combine(folder,row.GetProperty("file").GetString()+".bytes")));
            int nv=reader.ReadInt32(),ni=reader.ReadInt32();var part=new Part{name=row.GetProperty("name").GetString(),rest=new Point3[nv],triangles=new int[ni]};
            for(int i=0;i<nv;i++)part.rest[i]=new Point3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());reader.BaseStream.Position+=nv*12;
            for(int i=0;i<ni;i++)part.triangles[i]=reader.ReadInt32();parts.Add(part);
        }
        (Part part,SurfaceAnchor anchor) Bind(float x,float z)
        {
            float highest=float.NegativeInfinity;Part part=null;SurfaceAnchor hit=default;
            foreach(var p in parts)for(int i=0;i<p.triangles.Length;i+=3)
            {
                var a=p.rest[p.triangles[i]];var b=p.rest[p.triangles[i+1]];var c=p.rest[p.triangles[i+2]];
                float ax=(float)a.X,ay=(float)a.Y,az=(float)a.Z,bx=(float)b.X,by=(float)b.Y,bz=(float)b.Z,cx=(float)c.X,cy=(float)c.Y,cz=(float)c.Z;
                float determinant=(bz-cz)*(ax-cx)+(cx-bx)*(az-cz);if(determinant==0)continue;
                float u=((bz-cz)*(x-cx)+(cx-bx)*(z-cz))/determinant,v=((cz-az)*(x-cx)+(ax-cx)*(z-cz))/determinant;
                if(u<0||v<0||u+v>1)continue;float y=u*ay+v*by+(1-u-v)*cy;
                if(y>highest){highest=y;part=p;hit=new SurfaceAnchor(p.name,i/3,new Point3(u,v,1-u-v));}
            }
            if(part==null)throw new Exception("No original triangle");return(part,hit);
        }
        int accepted=0,rejected=0;
        for(int stitch=0;stitch<6;stitch++)foreach(float side in new[]{-1f,1f})
        {
            float z=F("suture.z_start")+(F("suture.z_end")-F("suture.z_start"))*stitch/5;
            float width=F("cut.half_width")*F("closure.skin_initial")*MathF.Sqrt(MathF.Max(0,1-z*z/(F("cut.half_length")*F("cut.half_length"))));
            var hit=Bind(side*(width+F("suture.spacing")/2*F("suture.skin_gather")),z+field);var p=hit.part;
            var protect=p.rest.Select(v=>Math.Abs(v.X)>=F("needle.influence_x")||Math.Abs(v.Z-field)>=F("cut.half_length")+F("needle.influence_z")||v.Y<=F("cut.anatomy_y")||side*v.X<=0).ToArray();
            float offset=-side*width*F("needle.approximation");var taper=p.rest.Select(v=>Math.Abs(v.X)/Math.Max(Math.Abs(v.X),Math.Abs(offset)/F("needle.approximation"))).ToArray();
            double Cubic(double value){double t=Math.Max(0,Math.Min(1,value));return t*t*(3-2*t);}
            var weights=p.rest.Select(v=>Cubic(1-Math.Abs(v.Z-(z+field))/F("needle.influence_z"))*Cubic(1-Math.Max(0,Math.Abs(v.X)-width)/(F("needle.influence_x")-width))).ToArray();
            var pull=new Pull("skin/"+stitch+"/"+side,hit.anchor,hit.anchor,new Point3(offset,0,0),new Point3(0,0,0),F("needle.influence_z")+F("needle.influence_x"),1);
            var limits=new Limits(p.rest.Length,p.triangles.Length/3,14,p.rest.Length,F("needle.max_displacement"),F("projection.bin_size")*F("projection.bin_size")*F("needle.min_area_ratio"),F("needle.float_tolerance")/F("projection.bin_size"));
            Console.WriteLine("CASE stitch="+stitch+" side="+side+" part="+p.name+" anchorTriangle="+hit.anchor.Triangle+" bary="+hit.anchor.Barycentric+" offset_m="+offset);
            try{var response=SutureSkinResponse.Evaluate(p.name,p.rest,p.triangles,protect,Array.Empty<Pull>(),new[]{pull},limits,taper,weights);accepted++;Console.WriteLine("ACCEPT anchorResidual_m="+response.Anchors[0].ResidualMetres+" applied="+(response.Anchors[0].DeformedPositionMetres-response.Anchors[0].RestPositionMetres));}
            catch(ArgumentException e){rejected++;Console.WriteLine("REJECT "+e.Message);}
        }
        Console.WriteLine("SOURCE_EXPORT_REPLAY accepted="+accepted+" rejected="+rejected+" originalExportMetres=true UnityExecution=false exact239Replay=false clinicalValidation=false");
    }
}
