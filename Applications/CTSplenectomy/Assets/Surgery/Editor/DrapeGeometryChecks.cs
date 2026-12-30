using System;
using System.Linq;
using DCL.Surgery;
using DCL.SoftTissue;
using UnityEngine;

public static class DrapeGeometryChecks
{
    public static void CheckAndBuild()
    {
        Check();
        BuildMac.Build();
    }
    public static void Check(){Check(false);Check(true);}
    // physics: the drapes settle as cloth (ClothDrape); a settled sheet hangs, so its footprint shrinks and its hanging sides face outward.
    static void Check(bool physics)
    {
        var p=SurgeryProfile.Load();float F(string id,string unit="m")=>p.Get(id,unit);
        var root=new GameObject("Drape geometry check");var material=new Material(Shader.Find("DCL/StandardLit"));
        var extent=new Vector2(F("drape.half_x"),F("drape.half_z"));var central=new Vector2(F("drape.central_half_x"),F("drape.central_half_z"));
        float field=F("support.centre.z");
        // Synthetic curved support uses registered dimensions; this is a geometry fixture, not canine anatomy.
        float Patient(float x,float z)=>Mathf.Abs(x)<=central.x&&Mathf.Abs(z-field)<=central.y?F("drape.top_y")-x*x/central.x-(z-field)*(z-field)/central.y:float.NegativeInfinity;
        try
        {
            var visual=new ProcedureVisuals(root.transform,material,new[]{material,material,material,material},(int)F("drape.mesh_stations","count"),(int)F("layer.stations","count"),extent,central,F("drape.top_y"),F("drape.wrinkle"),field,new Vector2(F("drape.aperture_x"),F("drape.aperture_z")),F("layer.depth_step"),new Vector2(F("explore.omentum_retract_x"),F("explore.peritoneum_retract_x")),new Vector2(F("cut.half_width"),F("cut.half_length")),F("layer.bevel"),F("drape.mesh_clearance"),F("drape.stack_step"),(int)F("drape.height_iterations","count"),F("drape.fallback_surface_y"),F("cavity.display_depth"),Patient,(x,z)=>Mathf.Abs(x)<=extent.x?F("drape.fallback_surface_y"):float.NegativeInfinity,F("drape.edge_drop_slope","ratio"),F("explore.retained_membrane_width","ratio"),F("explore.retained_omentum_inset","ratio"),F("explore.retained_omentum_lift_layers","ratio")*F("layer.depth_step"),F("drape.sag_per_pass"),0,physics?ClothDrapeChecks.Settings(p):(ClothDrape.Settings?)null);
            var filters=root.GetComponentsInChildren<ClothUnfold>(true).Select(c=>c.GetComponent<MeshFilter>()).ToArray();Need(filters.Length==5,"Five independent sheets, one central mesh required");
            for(int i=0;i<filters.Length;i++)
            {
                var mesh=filters[i].sharedMesh;var v=mesh.vertices;var normals=mesh.normals;var bounds=mesh.bounds;
                if(physics){float stretch=1+p.Get("drape.cloth.strain_limit","ratio");Need(bounds.size.x<=2*(i==4?central.x:extent.x)*stretch&&bounds.size.z<=2*(i==4?central.y:extent.y)*stretch,"Settled sheet larger than its stretched fabric: "+i);}
                else Need(Mathf.Approximately(bounds.size.x,2*(i==4?central.x:extent.x))&&Mathf.Approximately(bounds.size.z,2*(i==4?central.y:extent.y)),"Product footprint changed: "+i);
                Need(bounds.size.y>F("drape.wrinkle"),"Sheet has become a flat tile: "+i);
                Need(v.All(a=>float.IsFinite(a.x)&&float.IsFinite(a.y)&&float.IsFinite(a.z))&&normals.All(n=>float.IsFinite(n.y)&&(physics||n.y>0)),"Finite vertices and upward smooth normals required");
                var t=mesh.triangles;if(!physics)for(int k=0;k<t.Length;k+=3)Need(Vector3.Cross(v[t[k+1]]-v[t[k]],v[t[k+2]]-v[t[k]]).y>=0,"Cloth winding inverted");
                var unfold=filters[i].GetComponent<ClothUnfold>();unfold.Apply(0);unfold.Apply(F("drape.completion_ratio","ratio"));unfold.Apply(1);
                Need(mesh.vertices.SequenceEqual(v)&&mesh.normals.SequenceEqual(normals),"Unfold must restore original surface and normals");
            }
            var a=filters[0].sharedMesh.bounds;var b=filters[2].sharedMesh.bounds;
            Need(Mathf.Min(a.max.x,b.max.x)>Mathf.Max(a.min.x,b.min.x)&&Mathf.Min(a.max.z,b.max.z)>Mathf.Max(a.min.z,b.min.z),"Boundary sheets must overlap, not tile");
            var inner=filters[4].sharedMesh.vertices.Take((int)F("drape.mesh_stations","count")+1);
            foreach(var v in inner)Need(Mathf.Approximately(v.x*v.x/(F("drape.aperture_x")*F("drape.aperture_x"))+(v.z-field)*(v.z-field)/(F("drape.aperture_z")*F("drape.aperture_z")),1),"Oval aperture discontinuity");
            Need(visual.DrapesClearSupport,"Cloth penetrates patient fixture");
            var ray=new Ray(new Vector3(0,F("drape.top_y")+central.y,field),Vector3.down);
            Need(visual.TryClothPoint(ray,out var hit)&&Mathf.Approximately(hit.y,visual.ClothHeight(0,0)),"Cloth pointer does not hit its visible centre");
            // Between the fixture tabletop edge (extent.x) and the outer cloth edge, where the free edge must hang.
            var lateral=new Ray(new Vector3((extent.x+Mathf.Min(central.x,F("drape.aperture_x")+2*extent.x))/2,F("drape.top_y")+central.y,field),Vector3.down);
            bool hung=visual.TryClothPoint(lateral,out var edge);Need(hung&&edge.y<F("drape.fallback_surface_y"),$"Free edge must hang below tabletop: hit={hung} y={edge.y:F4} at x={lateral.origin.x:F4}");
            Debug.Log("DCL_DRAPE_GEOMETRY PASS "+(physics?"settled":"heightfield")+" five sheets, product footprints, curved support, finite smooth normals, winding, unfold/reset, overlap, oval, patient clearance");
        }
        finally
        {
            foreach(var f in root.GetComponentsInChildren<MeshFilter>(true))UnityEngine.Object.DestroyImmediate(f.sharedMesh);
            foreach(var c in root.GetComponentsInChildren<MeshCollider>(true))UnityEngine.Object.DestroyImmediate(c.sharedMesh);
            UnityEngine.Object.DestroyImmediate(root);UnityEngine.Object.DestroyImmediate(material);
        }
    }
    static void Need(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
}
