using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace PrismSnap;

// The optional reference test is fed copies in a new, private test directory.
// It runs ordinary file-open, rotate, undo and project operations on each copy.
internal sealed partial class App
{
    async Task GuideSamples(string dir)
    {
        var staging=Path.Combine(dir,"input");
        var result=Path.Combine(dir,"result");
        if(!Testing||!Directory.Exists(staging)||Directory.Exists(result))
            throw new InvalidOperationException("Expected a fresh help-file fixture");
        var inputs=Directory.GetFiles(staging,"*.gif").OrderBy(x=>x,StringComparer.Ordinal).Take(70).ToArray();
        if(inputs.Length==0||inputs.Any(f=>new FileInfo(f).Length>2_000_000))throw new InvalidDataException("Sample size");
        Directory.CreateDirectory(result);
        var board=new Desk(this);
        P.RememberFiles=false;P.ConfirmClose=false;
        using var log=new StreamWriter(Path.Combine(dir,"reading.tsv")){AutoFlush=true};
        try{
            foreach(var p in inputs){
                var tag=Path.GetFileNameWithoutExtension(p);
                if(!System.Text.RegularExpressions.Regex.IsMatch(tag,"^[A-Za-z0-9_]+$"))throw new InvalidDataException("Sample name");
                var stem=Path.Combine(result,tag);
                byte[] bytes=File.ReadAllBytes(p);
                board.OpenPaths(new[]{p});
                if(board.Current is not {} doc||doc.Path!=p)throw new IOException(tag);
                var frame=doc.Editor;
                var initial=frame.Render();
                frame.Run("rotate");var rotated=frame.Render();
                if(rotated.PixelWidth!=initial.PixelHeight||rotated.PixelHeight!=initial.PixelWidth)throw new InvalidDataException("Dimensions "+tag);
                Images.Save(stem+"-right.png",rotated);
                frame.Run("undo");
                if(!DialogProof.Same(initial,frame.Render()))throw new InvalidDataException("Undo "+tag);
                Images.Save(stem+"-undo.png",frame.Render());
                frame.SaveProject(stem+".prism");
                var saved=Artboard.LoadProject(stem+".prism");
                if(!DialogProof.Same(initial,saved.Render()))throw new InvalidDataException("Prism "+tag);
                Images.Save(stem+"-project.png",saved.Render());
                frame.Exchange().Save(stem+".fsc");
                var converted=Artboard.FromCapture(CaptureFile.Open(stem+".fsc"));
                if(!DialogProof.Same(initial,converted.Render()))throw new InvalidDataException("FSC "+tag);
                Images.Save(stem+"-exchange.png",converted.Render());
                if(!bytes.SequenceEqual(File.ReadAllBytes(p)))throw new InvalidDataException("Input changed "+tag);
                if(tag is "SettingsWindow_1" or "SettingsWindow_2" or "CapturePanel" or "ScreenRecorder" or "WorkspacesTabs"){
                    File.WriteAllText(stem+"-ocr.txt",await TextLens.Read(initial));
                    var ocr=new OcrStudio(this,null,initial);
                    try{await ocr.ReadText();File.WriteAllText(stem+"-ocr-auto.txt",ocr.Result);}
                    finally{ocr.Close();}
                }
                log.WriteLine($"{tag}\tPASS\t{initial.PixelWidth}\t{initial.PixelHeight}");
                doc.Editor.Dirty=false;board.CloseDoc(doc);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
        }finally{board.Docs.ForEach(d=>d.Editor.Dirty=false);board.Close();}
    }
}
