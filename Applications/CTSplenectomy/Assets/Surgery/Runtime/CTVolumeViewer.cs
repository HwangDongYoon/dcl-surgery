using System;
using System.IO;
using UnityEngine;

namespace DCL.Surgery
{
    public sealed class CTVolumeViewer : MonoBehaviour
    {
        [Serializable] class Volume {public int width,height,depth,chunk_depth;public float window_centre,window_width,playback_slices_per_second;}
        public event Action Changed;
        public Texture2D SliceTexture {get;private set;}
        public int SliceIndex {get;private set;}
        public int SliceCount=>volume==null?0:volume.depth;
        public bool IsPlaying {get;private set;}
        public float WindowCentre {get;private set;}
        public float WindowWidth {get;private set;}
        Volume volume;int loadedChunk=-1;byte[] chunkData;Color32[] pixels;float nextFrame;
        void Awake()
        {
            var m=Resources.Load<TextAsset>("CTVolume/manifest");if(m==null)throw new InvalidDataException("Original CT volume missing");
            volume=JsonUtility.FromJson<Volume>(m.text);WindowCentre=volume.window_centre;WindowWidth=volume.window_width;
            SliceTexture=new Texture2D(volume.width,volume.height,TextureFormat.RGBA32,false){name="Original CT axial slice",filterMode=FilterMode.Bilinear};pixels=new Color32[volume.width*volume.height];SetSlice(volume.depth/2);
        }
        public void SetSlice(int index)
        {
            SliceIndex=Mathf.Clamp(index,0,SliceCount-1);int which=SliceIndex/volume.chunk_depth;
            if(which!=loadedChunk){var asset=Resources.Load<TextAsset>("CTVolume/chunk_"+which.ToString("000"));if(asset==null)throw new InvalidDataException("CT slice chunk missing");chunkData=asset.bytes;Resources.UnloadAsset(asset);loadedChunk=which;}
            byte[] raw=chunkData;int offset=SliceIndex%volume.chunk_depth*pixels.Length*2;
            if(offset+pixels.Length*2>raw.Length)throw new InvalidDataException("CT chunk length");
            float lower=WindowCentre-WindowWidth/2;
            for(int p=0;p<pixels.Length;p++){int i=offset+p*2;short value=(short)(raw[i]|raw[i+1]<<8);byte gray=(byte)Mathf.Clamp((value-lower)/WindowWidth*255,0,255);pixels[Mirrored(p,volume.width)]=new Color32(gray,gray,gray,255);}
            SliceTexture.SetPixels32(pixels);SliceTexture.Apply(false);Changed?.Invoke();
        }
        // The source runs from the patient's left (origin +x, direction -x). Transverse CT is shown the other way round, the patient's right on the
        // viewer's left (MSD Veterinary Manual, Computed Tomography in Animals; for a dog on its back Samii et al. 1998), so each row is mirrored.
        internal static int Mirrored(int pixel,int width)=>pixel-pixel%width+width-1-pixel%width;
        internal void CheckSidesForTest()
        {
            int row=volume.height/2*volume.width,offset=SliceIndex%volume.chunk_depth*pixels.Length*2;float lower=WindowCentre-WindowWidth/2;bool uneven=false;
            for(int x=0;x<volume.width;x++){int i=offset+(row+x)*2;byte gray=(byte)Mathf.Clamp(((short)(chunkData[i]|chunkData[i+1]<<8)-lower)/WindowWidth*255,0,255);if(pixels[row+volume.width-1-x].r!=gray)throw new Exception("CT slice is not shown with the patient's right on the viewer's left");uneven|=pixels[row+x].r!=gray;}
            if(!uneven)throw new Exception("CT side check met a symmetric row");
        }
        public void SetWindow(float centre,float width){if(float.IsNaN(centre)||float.IsInfinity(centre)||float.IsNaN(width)||float.IsInfinity(width)||width<=0)return;WindowCentre=centre;WindowWidth=width;SetSlice(SliceIndex);}
        public void TogglePlayback(){IsPlaying=!IsPlaying;nextFrame=Time.unscaledTime;Changed?.Invoke();}
        public void Pause(){IsPlaying=false;Changed?.Invoke();}
        void Update(){if(!IsPlaying||Time.unscaledTime<nextFrame)return;SetSlice((SliceIndex+1)%SliceCount);nextFrame=Time.unscaledTime+1/volume.playback_slices_per_second;}
        void OnDestroy(){if(SliceTexture!=null)Destroy(SliceTexture);chunkData=null;}
    }
}
