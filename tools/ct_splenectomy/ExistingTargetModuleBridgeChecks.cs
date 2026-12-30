using System;
using System.IO;
using System.Reflection;
using DCL.Surgery;

// Read-only bridge checks; no bundles/fixtures, Unity, players or user saves are created.
class ExistingTargetModuleBridgeChecks
{
    static int checks;
    static void Need(bool ok,string why){checks++;if(!ok)throw new Exception(why);}
    static void Reject(Action action,string why){bool rejected=false;try{action();}catch(Exception e)when(e is InvalidDataException||e is FileNotFoundException||e is System.Xml.XmlException){rejected=true;}Need(rejected,why);}
    static string Plist(string id="org.dcl.ctsurgery",string executable="DCL CT Surgery",string name="DCL CT Surgery") => "<plist><dict><key>CFBundleIdentifier</key><string>"+id+"</string><key>CFBundleExecutable</key><string>"+executable+"</string><key>CFBundleName</key><string>"+name+"</string></dict></plist>";
    static void Main(string[] args)
    {
        Need(ExistingMacBuildTarget.Resolve(Array.Empty<string>())==Path.GetFullPath("Builds/macOS/DCL CT Surgery.app"),"manual default unchanged");
        Reject(()=>ExistingMacBuildTarget.Resolve(new[]{ExistingMacBuildTarget.Option}),"missing target rejected");
        Reject(()=>ExistingMacBuildTarget.Resolve(new[]{ExistingMacBuildTarget.Option,"/tmp/new.app"}),"new/other app rejected before creation");
        Reject(()=>ExistingMacBuildTarget.Resolve(new[]{ExistingMacBuildTarget.Option,ExistingMacBuildTarget.Target,ExistingMacBuildTarget.Option,ExistingMacBuildTarget.Target}),"duplicate option rejected");
        ExistingMacBuildTarget.ValidateIdentity(new StringReader(Plist()));Need(true,"expected identity");
        Reject(()=>ExistingMacBuildTarget.ValidateIdentity(new StringReader(Plist("other.bundle"))),"other bundle ID rejected");
        Reject(()=>ExistingMacBuildTarget.ValidateIdentity(new StringReader(Plist(executable:"Other"))),"other executable rejected");
        Reject(()=>ExistingMacBuildTarget.ValidateIdentity(new StringReader(Plist(name:"Other"))),"other app name rejected");
        Reject(()=>ExistingMacBuildTarget.ValidateIdentity(new StringReader(Plist().Replace("</dict>","<key>CFBundleIdentifier</key><string>org.dcl.ctsurgery</string></dict>"))),"duplicate identity rejected");
        Reject(()=>ExistingMacBuildTarget.ValidateIdentity(new StringReader("<plist><dict><key>CFBundleIdentifier</key><true/></dict></plist>")),"mistyped/missing identity rejected");
        Reject(()=>ExistingMacBuildTarget.RequireOrdinaryPath("/missing-dcl-existing-target"),"missing component rejected");
        if((File.GetAttributes("/var")&FileAttributes.ReparsePoint)!=0)Reject(()=>ExistingMacBuildTarget.RequireOrdinaryPath("/var"),"existing system symlink rejected without creating a fixture");
        Need(ExistingMacBuildTarget.Resolve(new[]{ExistingMacBuildTarget.Option,ExistingMacBuildTarget.Target})==ExistingMacBuildTarget.Target,"actual old target read-only identity/ordinary-path/current-UID checks");

        Assembly assembly=typeof(ExistingTargetModuleBridgeChecks).Assembly;string path=assembly.Location;
        var first=LoadedModuleAudit.Capture(assembly,path,path);
        Need(first.status=="MATCH"&&first.loadedMvid==first.physicalMvid&&first.physicalBytes>0,"CLR test module MVID/file qualification");
        Need(first.physicalSha256!=null&&first.meaning.Contains("not loaded-memory"),"physical SHA meaning explicit");
        var final=LoadedModuleAudit.Capture(assembly,path,path);Need(LoadedModuleAudit.SameOriginal(first,final),"stable first/final original");
        final.physicalSha256="changed";Need(!LoadedModuleAudit.SameOriginal(first,final),"changed final physical original rejected");
        Need(LoadedModuleAudit.Capture(assembly,"",path).status=="UNKNOWN","unavailable engine path unknown");
        Need(LoadedModuleAudit.Capture(assembly,path,null).status=="UNKNOWN","missing explicit original unknown, no fallback");
        Need(LoadedModuleAudit.Capture(assembly,path,path+".absent").status=="UNKNOWN","missing physical original unknown");
        Need(LoadedModuleAudit.Capture(assembly,typeof(string).Assembly.Location,path).status=="FAIL","different loaded path never silently relabelled as original");
        Need(LoadedModuleAudit.Capture(typeof(string).Assembly,path,path).status=="FAIL","loaded/file module ID mismatch fails");
        Need(LoadedModuleAudit.Capture(assembly,args[0],args[0]).status=="FAIL","non-PE physical original fails");
        Need(!LoadedModuleAudit.SameOriginal(null,first),"no first evidence never qualifies final");
        Console.WriteLine("EXISTING_TARGET_MODULE_BRIDGE_CHECKS PASS assertions="+checks+" UnityLaunches=0 appWrites=0 clinicalValidation=false; CLR fixture is not Unity-loaded evidence");
    }
}
