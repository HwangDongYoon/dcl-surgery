using System;
using DCL.Rendering;
using UnityEngine;
// Two synthetic cloth quads at known heights: the map keeps world x/z orientation, the lowest cloth and uncovered texels.
public static class DrapeFibreSupportCheck
{
    static GameObject Quad(string name,float x0,float x1,float z0,float z1,float y,Material material)
    {
        var go=new GameObject(name);var mesh=new Mesh{vertices=new[]{new Vector3(x0,y,z0),new Vector3(x1,y,z0),new Vector3(x0,y,z1),new Vector3(x1,y,z1)},triangles=new[]{0,2,1,1,2,3}};mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;return go;
    }
    public static void Check()
    {
        var material=new Material(Shader.Find("DCL/StandardLit"));
        var a=Quad("cloth a",-0.1f,0.1f,0f,0.1f,0.1f,material);var b=Quad("cloth b",-0.1f,0f,-0.1f,-0.05f,0.2f,material);var c=Quad("cloth c low",0.05f,0.1f,0.05f,0.1f,0.08f,material);
        var host=new GameObject("support");var readback=new Texture2D(1024,1024,TextureFormat.RGBAFloat,false);
        try
        {
            var support=host.AddComponent<DrapeFibreSupport>();support.Configure(new Renderer[]{a.GetComponent<Renderer>(),b.GetComponent<Renderer>(),c.GetComponent<Renderer>()},0.0025f);support.Refresh();
            if(!support.Covering)throw new Exception("No cloth coverage");
            var previous=RenderTexture.active;RenderTexture.active=support.Map;readback.ReadPixels(new Rect(0,0,1024,1024),0,0);readback.Apply();RenderTexture.active=previous;
            var rect=support.Rect;
            float At(float x,float z){var uv=new Vector2((x-rect.x)*rect.z,(z-rect.y)*rect.w);return readback.GetPixelBilinear(uv.x,uv.y).r;}
            void Near(float x,float z,float expected){float y=At(x,z);if(Mathf.Abs(y-expected)>1e-3f)throw new Exception($"Map height at ({x},{z}) is {y}, expected {expected}");}
            Near(-0.05f,0.025f,0.1f);Near(0.025f,0.075f,0.1f);Near(-0.05f,-0.075f,0.2f);Near(0.075f,0.075f,0.08f);
            if(At(0.05f,-0.075f)<1000)throw new Exception("Uncovered texel reported cloth");
            if(At(-0.05f,-0.025f)<1000)throw new Exception("Gap between cloth quads reported cloth");
            Debug.Log("DCL_DRAPE_FIBRE_MAP PASS orientation=xz lowestCloth=true uncovered=true device="+SystemInfo.graphicsDeviceType+" synthetic=true clinical=false");
        }
        finally{UnityEngine.Object.DestroyImmediate(host);UnityEngine.Object.DestroyImmediate(a);UnityEngine.Object.DestroyImmediate(b);UnityEngine.Object.DestroyImmediate(c);UnityEngine.Object.DestroyImmediate(readback);}
    }
}
