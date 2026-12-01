using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;
using MasanUpdater;
namespace MasanLauncher {
 public sealed class TrialIdentity {
  public string TransactionId {get;set;}
  public string Nonce {get;set;}
  public int ProcessId {get;set;}
  public long StartTicks {get;set;}
 }
 public sealed class Launcher {
  readonly string app, journal;
  readonly UpdateTransaction tx;
  readonly JavaScriptSerializer json = new JavaScriptSerializer();
  public Launcher(string journalPath,string executable) {
   journal=Path.GetFullPath(journalPath); app=Path.GetFullPath(executable); tx=new UpdateTransaction(journal);
  }
  public static void WaitExit(int pid,long ticks,int timeout) {
   Process p; try {p=Process.GetProcessById(pid);} catch(ArgumentException){return;}
   using(p) {if(p.StartTime.ToUniversalTime().Ticks!=ticks)return;
    if(!p.WaitForExit(timeout))throw new TimeoutException("App chưa thoát.");
   }
  }
  void Stop(TrialIdentity id) {
   Process p; try {p=Process.GetProcessById(id.ProcessId);} catch(ArgumentException){return;}
   using(p) {
    if(p.StartTime.ToUniversalTime().Ticks!=id.StartTicks)return;
    if(!String.Equals(p.MainModule.FileName,app,StringComparison.OrdinalIgnoreCase))throw new IOException("Sai process identity.");
    p.Kill(); if(!p.WaitForExit(10000))throw new IOException("Trial chưa dừng.");
   }
  }
  void Save(TrialIdentity id) {
   CheckPaths();
   Directory.CreateDirectory(Path.GetDirectoryName(journal));
   byte[] bytes=System.Text.Encoding.UTF8.GetBytes(json.Serialize(id));
   using(var s=new FileStream(journal+".trial.tmp",FileMode.Create,FileAccess.Write,FileShare.None)){s.Write(bytes,0,bytes.Length);s.Flush(true);}
   if(File.Exists(journal+".trial"))File.Replace(journal+".trial.tmp",journal+".trial",null);
   else File.Move(journal+".trial.tmp",journal+".trial");
  }
  static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
  static bool Inside(string a,string b){return a.StartsWith(b.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);}
  static string Safe(string path){
   if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path)||path.StartsWith(@"\\")||path.IndexOf(':',2)>=0)throw new IOException("Đường dẫn phải local tuyệt đối, không ADS.");
   string full=Path.GetFullPath(path);
   if(!Same(full,path))throw new IOException("Đường dẫn không canonical.");
   for(string q=full;!String.IsNullOrEmpty(q);q=Path.GetDirectoryName(q)){
    try{if((File.GetAttributes(q)&FileAttributes.ReparsePoint)!=0)throw new IOException("Reparse point bị từ chối.");}
    catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
   }
   return full;
  }
  void CheckPaths(){
   Safe(app);Safe(journal);
   if(Inside(journal,Path.GetDirectoryName(app)))throw new IOException("Journal phải ngoài install.");
   foreach(string suffix in new[]{"",".tmp",".trial",".trial.tmp",".ready"})Safe(journal+suffix);
  }
  void Validate(UpdateTransactionRecord r){
   CheckPaths();Guid id;
   if(r==null||!Guid.TryParseExact(r.Id,"N",out id)||!Enum.IsDefined(typeof(TransactionState),r.State)||!Same(Safe(r.InstallRoot),Path.GetDirectoryName(app)))throw new IOException("Journal id/state/install root không hợp lệ.");
   string stage=Safe(r.StageRoot),backup=Safe(r.BackupRoot),work=Path.GetDirectoryName(journal);
   if(!Inside(stage,work)||!Inside(backup,work)||Same(stage,backup)||Inside(stage,backup)||Inside(backup,stage)||Inside(stage,r.InstallRoot)||Inside(backup,r.InstallRoot)||Inside(r.InstallRoot,stage)||Inside(r.InstallRoot,backup))throw new IOException("Stage/backup ngoài trusted work root hoặc chồng nhau.");
   if(r.Files==null||r.Files.Count==0||r.Files.Count>10000)throw new IOException("Danh sách file không hợp lệ.");
   var seen=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(var f in r.Files){
    if(f==null)throw new IOException("File null.");
    string rel=ManifestValidator.NormalizeRelativePath(f.RelativePath);
    if(!String.Equals(rel,f.RelativePath,StringComparison.Ordinal)||!seen.Add(rel)||!ManifestValidator.DefaultApplicationFilePolicy(rel))throw new IOException("File ngoài policy/duplicate.");
    string target=Safe(Path.Combine(r.InstallRoot,rel.Replace('/',Path.DirectorySeparatorChar)));
    string saved=Safe(Path.Combine(backup,rel.Replace('/',Path.DirectorySeparatorChar)));
    Safe(Path.Combine(stage,rel.Replace('/',Path.DirectorySeparatorChar)));
    if(!Same(Safe(f.TargetPath),target)||!Same(Safe(f.BackupPath),saved))throw new IOException("Journal redirect target/backup.");
    Safe(target+".update-"+r.Id);
   }
  }
  void Recover() {
   CheckPaths();
   var r=tx.Load();
   if(r==null)return; Validate(r);
   if(r.State==TransactionState.Committed || r.State==TransactionState.RolledBack){CleanupSidecarsBestEffort();return;}
   if(File.Exists(journal+".trial")){
    var id=json.Deserialize<TrialIdentity>(File.ReadAllText(journal+".trial"));
    if(id==null || id.TransactionId!=r.Id || id.ProcessId<=0)throw new IOException("Trial identity chưa rõ; cần xác minh thủ công.");
    Stop(id);
   }else if(r.State==TransactionState.Trial)throw new IOException("Thiếu trial identity; chưa được rollback.");
    tx.Rollback(r);
    CleanupSidecarsBestEffort();
  }
  // Caller giữ ACL journal, xác nhận mọi app process đã thoát, callback chỉ apply gói đã verify.
  public bool Run(int oldPid,long oldTicks,int exitTimeout,int readyTimeout,Func<UpdateTransaction,UpdateTransactionRecord> applyVerified=null) {
   if(exitTimeout<1 || readyTimeout<1 || readyTimeout>600000)throw new ArgumentOutOfRangeException("timeout");
   using(var gate=new Mutex(false,@"Global\MASAN-UPDATE-LAUNCHER")) {
    bool held=false;
    try {
     try{held=gate.WaitOne(0);}catch(AbandonedMutexException){held=true;}
     if(!held)throw new IOException("Launcher khác đang chạy.");
     if(oldPid>0)WaitExit(oldPid,oldTicks,exitTimeout);
     Recover();
     if(applyVerified==null){using(var p=Start(null)){} return true;}
     Process child=null;
     try {
      var r=applyVerified(tx); Validate(r);
      if(r.State!=TransactionState.Applied)throw new IOException("Cần transaction Applied.");
      File.Delete(journal+".ready");
      var id=new TrialIdentity{TransactionId=r.Id,Nonce=Guid.NewGuid().ToString("N")};
      Save(id); tx.MarkTrial(r);
      child=Start(id); id.ProcessId=child.Id; id.StartTicks=child.StartTime.ToUniversalTime().Ticks; Save(id);
      var timer=Stopwatch.StartNew();
      while(timer.ElapsedMilliseconds<readyTimeout){
       if(child.HasExited)throw new IOException("Trial crash trước ready.");
       CheckPaths();
       if(File.Exists(journal+".ready")){
        if(new FileInfo(journal+".ready").Length>4096)throw new IOException("Marker quá lớn.");
        TrialIdentity ready=null;
        try{ready=json.Deserialize<TrialIdentity>(File.ReadAllText(journal+".ready"));}catch(ArgumentException){}
        if(ready!=null && ready.TransactionId==id.TransactionId && ready.Nonce==id.Nonce && ready.ProcessId==id.ProcessId && ready.StartTicks==id.StartTicks){
         if(child.HasExited)throw new IOException("Trial đã thoát.");
         // Commit is the durable decision point.  Housekeeping failures after
         // it must never enter the trial-failure path and kill the accepted app.
         tx.Commit(r); CleanupSidecarsBestEffort(); return true;
        }
       }
       Thread.Sleep(50);
      }
      throw new TimeoutException("Trial timeout.");
     }catch {
      if(child!=null && !child.HasExited){child.Kill();if(!child.WaitForExit(exitTimeout))throw new IOException("Không xác nhận trial dừng; giữ journal.");}
      CheckPaths();
       var pending=tx.Load();if(pending!=null){Validate(pending);tx.Rollback(pending);}
       CleanupSidecarsBestEffort();return false;
     }finally{if(child!=null)child.Dispose();}
    }finally{if(held)gate.ReleaseMutex();}
   }
  }
  void CleanupSidecarsBestEffort() {
   foreach(string path in new[]{journal+".trial",journal+".ready"}) {
    try { if(File.Exists(path)) File.Delete(path); } catch(Exception) { }
   }
  }
  Process Start(TrialIdentity id){
   var info=new ProcessStartInfo(app){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(app)};
   if(id!=null){
    info.EnvironmentVariables["MASAN_UPDATE_TRANSACTION"]=id.TransactionId;
    info.EnvironmentVariables["MASAN_UPDATE_NONCE"]=id.Nonce;
    info.EnvironmentVariables["MASAN_UPDATE_READY_PATH"]=journal+".ready";
   }
   return Process.Start(info) ?? throw new IOException("Không tạo được app process.");
  }
 }
 internal static class Program {
  static int Main(string[] args){
   if(args.Length!=5){Console.Error.WriteLine("MasanLauncher <journal> <app.exe> <oldPid|0> <oldStartUtcTicks|0> <exitTimeoutMs>");return 2;}
   try{return new Launcher(args[0],args[1]).Run(Int32.Parse(args[2]),Int64.Parse(args[3]),Int32.Parse(args[4]),60000)?0:1;}
   catch(Exception e){Console.Error.WriteLine(e.Message);return 3;}
  }
 }
}
