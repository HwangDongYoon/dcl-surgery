#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace DCL.Surgery
{
    // macOS player: frames are paced by a target equal to the display's refresh rate, with the display sync of the window's Metal layer kept on.
    // With Unity's vsync, moving the spleen could lock the frame times at 17 and 33 ms in turn, although each frame's work fits into one
    // refresh (#236). The target alone is not enough: Unity then turns the display sync off, and the pictures reach a window unevenly.
    // -surgeryVSync restores Unity's vsync.
    sealed class MacFramePacing:MonoBehaviour
    {
        const string ObjC="/usr/lib/libobjc.A.dylib";
        [DllImport(ObjC)]static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC)]static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC,EntryPoint="objc_msgSend")]static extern IntPtr Get(IntPtr target,IntPtr selector);
        [DllImport(ObjC,EntryPoint="objc_msgSend")]static extern IntPtr At(IntPtr array,IntPtr selector,ulong index);
        [DllImport(ObjC,EntryPoint="objc_msgSend")]static extern byte Is(IntPtr target,IntPtr selector);
        [DllImport(ObjC,EntryPoint="objc_msgSend")]static extern byte Is(IntPtr target,IntPtr selector,IntPtr argument);
        [DllImport(ObjC,EntryPoint="objc_msgSend")]static extern void Set(IntPtr target,IntPtr selector,byte on);
        static readonly IntPtr isSynced=sel_registerName("displaySyncEnabled"),setSynced=sel_registerName("setDisplaySyncEnabled:"),responds=sel_registerName("respondsToSelector:"),
            sharedApplication=sel_registerName("sharedApplication"),windowList=sel_registerName("windows"),contentView=sel_registerName("contentView"),layerOf=sel_registerName("layer"),
            sublayers=sel_registerName("sublayers"),objectAt=sel_registerName("objectAtIndex:"),count=sel_registerName("count");
        int paced=-1;

        internal static void Attach(GameObject host,string[] args)
        {
            if(Application.isBatchMode||QualitySettings.vSyncCount==0||Array.IndexOf(args,"-surgeryVSync")>=0)return;
            host.AddComponent<MacFramePacing>();
        }
        // Every frame: Unity can replace the layer or its settings (full screen, new size), and the window can move to a display with another rate.
        // The target is used only while the sync reads back as on; in every other case Unity's vsync paces the frames.
        void Update()
        {
            int rate=0;
            try
            {
                int unsynced=0,synced=0;var windows=Get(Get(objc_getClass("NSApplication"),sharedApplication),windowList);
                for(ulong i=0,n=Count(windows);i<n;i++)KeepSynced(Get(Get(At(windows,objectAt,i),contentView),layerOf),ref synced,ref unsynced);
                // The sync cannot be kept on here: stop trying, so that the two ways do not alternate.
                if(unsynced>0)enabled=false;
                else if(synced>0)rate=Mathf.RoundToInt((float)Screen.mainWindowDisplayInfo.refreshRate.value);
            }
            catch(Exception e){enabled=false;Debug.LogWarning("DCL_FRAME_PACING failed "+e.GetType().Name);}
            if(rate==paced)return;paced=rate;
            QualitySettings.vSyncCount=rate>0?0:1;Application.targetFrameRate=rate>0?rate:-1;Debug.Log(rate>0?"DCL_FRAME_PACING rate="+rate:"DCL_FRAME_PACING vsync");
        }
        static void KeepSynced(IntPtr layer,ref int synced,ref int unsynced)
        {
            if(layer==IntPtr.Zero)return;
            if(Is(layer,responds,isSynced)!=0)
            {
                if(Is(layer,isSynced)==0)Set(layer,setSynced,1);
                if(Is(layer,isSynced)!=0)synced++;else unsynced++;
            }
            var below=Get(layer,sublayers);for(ulong i=0,n=Count(below);i<n;i++)KeepSynced(At(below,objectAt,i),ref synced,ref unsynced);
        }
        // Messages to a null object return 0.
        static ulong Count(IntPtr array)=>(ulong)Get(array,count).ToInt64();
    }
}
#endif
