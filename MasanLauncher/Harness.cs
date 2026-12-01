using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using MasanUpdater;
namespace MasanLauncher {
 internal static class Harness {
  static int Main() {
   string marker=Environment.GetEnvironmentVariable("MASAN_UPDATE_READY_PATH");
   if(marker!=null){
    string mode=Environment.GetEnvironmentVariable("MASAN_TEST_MODE");
    if(mode=="crash")return 7;
    if(mode=="ready" || mode=="stale" || mode=="ready-lock"){
     using(var p=Process.GetCurrentProcess()){
      var id=new TrialIdentity{TransactionId=Environment.GetEnvironmentVariable("MASAN_UPDATE_TRANSACTION"),Nonce=Environment.GetEnvironmentVariable("MASAN_UPDATE_NONCE"),ProcessId=p.Id,StartTicks=p.StartTime.ToUniversalTime().Ticks};
      if(mode=="stale")id.Nonce="stale";
      File.WriteAllText(marker,new JavaScriptSerializer().Serialize(id));
      if(mode=="ready-lock"){
       using(var markerLock=new FileStream(marker,FileMode.Open,FileAccess.Read,FileShare.Read)) System.Threading.Thread.Sleep(5000);
       return 0;
      }
     }
    }
    System.Threading.Thread.Sleep(5000);return 0;
   }
   string dir=Path.Combine(Path.GetTempPath(),"masan-launcher-"+Guid.NewGuid().ToString("N"));
   Directory.CreateDirectory(dir);
   try {
    string app=typeof(Harness).Assembly.Location;
   foreach(string forbidden in new[]{"MasanLauncher.exe","settings.json","recipe.xml","Server_Service/payload.dll","bootstrap/MasanLauncher.exe"}){
    if(ManifestValidator.DefaultApplicationFilePolicy(forbidden))throw new Exception("FAIL policy accepted "+forbidden);
    Console.WriteLine("PASS policy "+forbidden);
   }
    // Journal InstallRoot phải chứa executable; fixture đặt payload tạm cạnh harness, không dùng app thật.
    string install=Path.GetDirectoryName(app);
   string name="MASAN-SERIALIZATION.exe";
    string target=Path.Combine(install,name);
    try {
     foreach(string bad in new[]{"target","backup","stage","relative","state","intent"}){
      File.WriteAllText(target,"unchanged");
      string stage=Path.Combine(dir,"negative-"+bad);Directory.CreateDirectory(stage);
      string journal=Path.Combine(dir,"negative-"+bad+".json");
      var tx=new UpdateTransaction(journal);
      var r=tx.Prepare(install,stage,stage+"-backup",new List<UpdateFile>{new UpdateFile{Path=name,Size=0,Sha256=new string('0',64)}});
      if(bad=="target")r.Files[0].TargetPath=Path.Combine(dir,"victim.dll");
      if(bad=="backup")r.Files[0].BackupPath=Path.Combine(dir,"victim.dll");
      if(bad=="stage")r.StageRoot=Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar);
      if(bad=="relative")r.Files[0].RelativePath="../victim.dll";
      if(bad=="state")r.State=(TransactionState)999;
      if(bad=="intent"){
       r.State=TransactionState.Trial;
       File.WriteAllText(journal+".trial",new JavaScriptSerializer().Serialize(new TrialIdentity{TransactionId=r.Id,Nonce="intent",ProcessId=0}));
      }
      File.WriteAllText(journal,new JavaScriptSerializer().Serialize(r));
      bool rejected=false;
      try{new Launcher(journal,app).Run(0,0,10000,1000);}catch(Exception e){if(e is IOException || e is ManifestValidationException)rejected=true;else throw;}
      if(!rejected || File.ReadAllText(target)!="unchanged")throw new Exception("FAIL negative "+bad);
      Console.WriteLine("PASS negative "+bad);
     }
    foreach(string mode in new[]{"ready","ready-lock","timeout","crash","stale"}){
      File.WriteAllText(target,"old");
      string stage=Path.Combine(dir,mode);Directory.CreateDirectory(stage);File.WriteAllText(Path.Combine(stage,name),"new");
      string journal=Path.Combine(dir,mode+".json");
      Environment.SetEnvironmentVariable("MASAN_TEST_MODE",mode);
      bool result=new Launcher(journal,app).Run(0,0,10000,1000,tx=>{
       var file=new UpdateFile{Path=name,Size=new FileInfo(Path.Combine(stage,name)).Length,Sha256=FileIntegrity.ComputeSha256(Path.Combine(stage,name))};
       var r=tx.Prepare(install,stage,stage+"-backup",new List<UpdateFile>{file});tx.Backup(r);tx.Apply(r);return r;
      });
      bool expectedCommit=mode=="ready" || mode=="ready-lock";
      if(result!=expectedCommit || File.ReadAllText(target)!=(expectedCommit?"new":"old"))throw new Exception("FAIL "+mode);
      Console.WriteLine("PASS "+mode);
     }
    }finally{File.Delete(target);Environment.SetEnvironmentVariable("MASAN_TEST_MODE",null);}
    return 0;
   }catch(Exception e){Console.Error.WriteLine(e);return 1;}
   // Giữ journal/backup fixture để truy nguyên; QA xóa sau khi thu thập log.
  }
 }
}
