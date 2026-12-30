using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;

// An explicit update of the existing owned bundle, never a new validation app.
public static class ExistingMacBuildTarget
{
    public const string Option="-surgeryExistingTarget";
    public const string Target="DCL CT Surgery.app";
    [DllImport("libc")] static extern uint getuid();
    public static string Resolve(string[] args)
    {
        int index=Array.IndexOf(args,Option);
        if(index<0)return Path.GetFullPath("Builds/macOS/DCL CT Surgery.app");
        if(Array.LastIndexOf(args,Option)!=index || index==args.Length-1 || args[index+1]!=Target)
            throw new InvalidDataException("Specify the exact existing target once: "+Target);
        Validate(args[index+1]);return Target;
    }
    public static void Validate(string path)
    {
        if(path!=Target || !Directory.Exists(path))throw new InvalidDataException("The approved existing app target is absent or different");
        var files=new[]{path,Path.Combine(path,"Contents/Info.plist"),Path.Combine(path,"Contents/MacOS/DCL CT Surgery"),Path.Combine(path,"Contents/Resources/Data/Managed/Assembly-CSharp.dll")};
        foreach(string file in files){
            RequireOrdinaryPath(file);
            var start=new ProcessStartInfo("/usr/bin/stat","-f %u \""+file.Replace("\\","\\\\").Replace("\"","\\\"")+"\"") { UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true };
            using(var process=Process.Start(start)){
                string owner=process.StandardOutput.ReadToEnd().Trim(),error=process.StandardError.ReadToEnd();process.WaitForExit();
                if(process.ExitCode!=0 || owner!=getuid().ToString())throw new InvalidDataException("Existing target is not owned by the current user: "+file+" "+error);
            }
        }
        using(var reader=File.OpenText(files[1]))ValidateIdentity(reader);
    }
    public static void RequireOrdinaryPath(string path)
    {
        if(!File.Exists(path)&&!Directory.Exists(path))throw new FileNotFoundException("Existing target component missing",path);
        for(string current=Path.GetFullPath(path);current!=null;current=Path.GetDirectoryName(current))
            if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Linked target/ancestor is not allowed: "+current);
    }
    public static void ValidateIdentity(TextReader source)
    {
        using(var reader=XmlReader.Create(source,new XmlReaderSettings{DtdProcessing=DtdProcessing.Ignore,XmlResolver=null})){
            var dict=XDocument.Load(reader).Root?.Element("dict");if(dict==null)throw new InvalidDataException("Expected XML app plist dictionary");
            var entries=dict.Elements().ToArray();
            foreach(var expected in new[]{("CFBundleIdentifier","org.dcl.ctsurgery"),("CFBundleExecutable","DCL CT Surgery"),("CFBundleName","DCL CT Surgery")}){
                var keys=entries.Select((entry,index)=>new{entry,index}).Where(p=>p.entry.Name=="key"&&p.entry.Value==expected.Item1).ToArray();
                if(keys.Length!=1 || keys[0].index==entries.Length-1 || entries[keys[0].index+1].Name!="string" || entries[keys[0].index+1].Value!=expected.Item2)
                    throw new InvalidDataException("Existing app bundle identity differs: "+expected.Item1);
            }
        }
    }
}
