using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace DCL.Rendering
{
    // Review-only capture for the drape fibre comparison; inactive unless -surgeryCaptureFrame <png> is given.
    // -surgeryDrapeFibreOff keeps the original unflattened fibres in the same binary.
    // -surgeryCapturePose px,py,pz,qx,qy,qz,qw,fov (world metres, quaternion, degrees) holds the main camera at a fixed review pose,
    // e.g. a Windows HilumCapture camera reference, so a reported frame can be reproduced on this host.
    // -surgeryCaptureHome leaves the case of -surgeryPreviewStage for the start page before the frame is taken, without saving.
    // Without either argument the frame shows the start page as after a launch.
    // It clears the stage 6-10 exploration lens shift (camera.exploration_shift_x), so the review frame matches the plain pose.
    [DefaultExecutionOrder(10000)]
    sealed class DrapeFibreCapture:MonoBehaviour
    {
        string path;float[] pose;
        void LateUpdate()
        {
            var camera=Camera.main;if(pose==null||camera==null)return;
            camera.transform.SetPositionAndRotation(new Vector3(pose[0],pose[1],pose[2]),new Quaternion(pose[3],pose[4],pose[5],pose[6]));camera.usePhysicalProperties=false;camera.lensShift=Vector2.zero;camera.fieldOfView=pose[7];
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var args=Environment.GetCommandLineArgs();int index=Array.IndexOf(args,"-surgeryCaptureFrame");
            if(index<0||index+1>=args.Length)return;
            // Batch mode starts at 640x480 whatever -screen-width/height say; camera framing reads Screen, so match the requested size.
            if(Application.isBatchMode){int w=Array.IndexOf(args,"-screen-width"),h=Array.IndexOf(args,"-screen-height");if(w>=0&&h>=0&&w+1<args.Length&&h+1<args.Length&&int.TryParse(args[w+1],out int sw)&&int.TryParse(args[h+1],out int sh))Screen.SetResolution(sw,sh,false);}
            var host=new GameObject("Drape fibre review capture");DontDestroyOnLoad(host);host.AddComponent<DrapeFibreCapture>().path=args[index+1];
        }
        IEnumerator Start()
        {
            for(int i=0;i<120;i++)yield return null;
            // -surgeryCaptureDrapes 1,1,1,1,0.5,0,0,0,0 poses stage 4 cloth and clamps for review without recording actions.
            // A tenth value picks the side the full drape opens first: 1 the far side (as without it), -1 the near side.
            var args=Environment.GetCommandLineArgs();int drapes=Array.IndexOf(args,"-surgeryCaptureDrapes");
            if(drapes>=0&&drapes+1<args.Length){var world=FindAnyObjectByType<DCL.Surgery.SurgeryWorld>();var values=args[drapes+1].Split(',');for(int i=0;i<values.Length&&i<world.Interaction.Drapes.Length;i++)world.Interaction.Drapes[i]=float.Parse(values[i],System.Globalization.CultureInfo.InvariantCulture);if(values.Length>9)FindAnyObjectByType<DCL.Surgery.SurgerySession>().FullDrapeFirstSide=values[9]=="-1"?-1:1;world.RefreshInteraction();}
            if(Array.IndexOf(args,"-surgeryCaptureHome")>=0){var session=DCL.Surgery.SurgerySession.Instance;FindAnyObjectByType<DCL.Surgery.SurgeryWorld>().SetStage(session.StageIndex,new System.Collections.Generic.HashSet<int>(),true,false,false);}
            // -surgeryCaptureView overview|operative|detail picks the review camera before the frame is taken.
            int poseArg=Array.IndexOf(args,"-surgeryCapturePose");
            if(poseArg>=0&&poseArg+1<args.Length){var values=Array.ConvertAll(args[poseArg+1].Split(','),v=>float.Parse(v,System.Globalization.CultureInfo.InvariantCulture));if(values.Length!=8||!Array.TrueForAll(values,float.IsFinite))throw new ArgumentException("-surgeryCapturePose needs 8 finite values");pose=values;}
            // Batch mode keeps a default 4:3 screen whatever -screen-width says, so the camera takes the capture's aspect before the view is
            // set: views that fit to the viewport (the stage 6-10 close view, #290) then fit the frame actually rendered.
            int Size(string flag,int fallback){int i=Array.IndexOf(args,flag);return i>=0&&i+1<args.Length&&int.TryParse(args[i+1],out int v)&&v>0?v:fallback;}
            int width=Size("-screen-width",Screen.width),height=Size("-screen-height",Screen.height);if(Application.isBatchMode&&Camera.main!=null)Camera.main.aspect=(float)width/height;
            int view=Array.IndexOf(args,"-surgeryCaptureView");if(view>=0&&view+1<args.Length)FindAnyObjectByType<DCL.Surgery.SurgeryWorld>().SetView(args[view+1]);
            for(int i=0;i<60;i++)yield return null;
            // Batch mode has no window to read back (for example while the Mac screen is locked), so render the main camera offscreen.
            if(Application.isBatchMode)
            {
                // Unthrottled batch frames are short, so give the camera the second of game time a 60 Hz window would have had.
                yield return new WaitForSeconds(1);yield return new WaitForEndOfFrame();var camera=Camera.main;
                void Shoot(string file)
                {
                // URP sizes the camera's intermediate colour from its target texture, so an 8-bit target clamped the render at 1 before the
                // highlight roll-off ran. A half-float target keeps the HDR range the on-screen camera has; the readback then clamps and
                // sRGB-encodes once, as the display's final blit does (#225 Goal A lamp roll-off).
                // A camera with a target texture takes its sample count from that texture, so give it the window's.
                var rt=new RenderTexture(width,height,24,RenderTextureFormat.ARGBHalf){antiAliasing=GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp?urp.msaaSampleCount:1};var previous=camera.targetTexture;
                camera.aspect=(float)rt.width/rt.height;camera.targetTexture=rt;camera.Render();camera.targetTexture=previous;camera.ResetAspect();var active=RenderTexture.active;RenderTexture.active=rt;
                var linear=new Texture2D(rt.width,rt.height,TextureFormat.RGBAHalf,false,true);linear.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);RenderTexture.active=active;
                var pixels=linear.GetPixels();for(int p=0;p<pixels.Length;p++){var c=pixels[p];pixels[p]=new Color(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g)),Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b)),1);}
                var image=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);image.SetPixels(pixels);image.Apply();
                System.IO.File.WriteAllBytes(file,image.EncodeToPNG());Destroy(linear);Destroy(image);rt.Release();
                }
                int coat=DCL.Surgery.CoatPass.Drawn,depth=DCL.Surgery.DepthFirstPass.Drawn;Shoot(path);Debug.Log("DCL_COAT_PASS in captured frame="+(DCL.Surgery.CoatPass.Drawn-coat)+" DCL_DEPTH_FIRST in captured frame="+(DCL.Surgery.DepthFirstPass.Drawn-depth));
                // -surgeryCapturePan <metres>: ten more frames, the camera sliding sideways by this much each time, to look for shimmer on fine shapes.
                int pan=Array.IndexOf(args,"-surgeryCapturePan");
                if(pan>=0&&pan+1<args.Length)
                {
                    float step=float.Parse(args[pan+1],System.Globalization.CultureInfo.InvariantCulture);var from=camera.transform.position;
                    for(int f=0;f<10;f++){camera.transform.position=from+camera.transform.right*(step*f);Shoot(System.IO.Path.ChangeExtension(path,null)+"-pan"+f+".png");}
                    camera.transform.position=from;
                }
            }
            else ScreenCapture.CaptureScreenshot(path);
            Debug.Log("DCL_DRAPE_FIBRE_CAPTURE "+path);
            for(int i=0;i<30;i++)yield return null;
            Application.Quit();
        }
    }
}
