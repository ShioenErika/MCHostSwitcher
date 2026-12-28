using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows.Forms;
using MCHostSwitcher.Core;
using MCHostSwitcher.UI;

internal static partial class V101RegressionTests
{
    private const string RefName = "singleplayer_uuid";
    private static byte[] ModernLevel(string id, bool duplicate = false, int dv = 4903, string name = null, bool snapshot = false)
    {
        var b = new List<byte>();
        AddTagHeader(b, 10, "");
        AddTagHeader(b, 10, "Data");
        if (dv > 0) AddInt(b, "DataVersion", dv);
        if (name != null)
        {
            AddTagHeader(b,10,"Version");
            AddString(b,"Name",name);
            AddString(b,"Series",snapshot ? "custom" : "main");
            AddTagHeader(b,1,"Snapshot");
            b.Add((byte)(snapshot ? 1 : 0));
            b.Add(0);
        }
        AddTagHeader(b, 10, "other");
        AddInt(b, RefName, 99); // nested names must survive edits
        b.Add(0);
        if (id != null)
        {
            for (int i = 0; i < (duplicate ? 2 : 1); ++i)
            {
                AddTagHeader(b, 11, RefName);
                WriteIntBE(b, 4);
                string hex = id.Replace("-", "");
                for (int j=0; j<32; j+=2) b.Add(Convert.ToByte(hex.Substring(j,2),16));
            }
        }
        AddLong(b, "Time", 55);
        b.AddRange(new byte[] {0,0,9,8,7});
        return b.ToArray();
    }

    private sealed class NewWorld
    {
        public string World, Data, Level, A, B;
        public WorkspaceContext Ctx;
        public HostReplaceService Svc = new HostReplaceService();
        public BackupRestoreService Undo = new BackupRestoreService();
        public NewWorld(string root)
        {
            World = Path.Combine(root, "saves", "Test中文");
            Data = Path.Combine(World,"players","data");
            Directory.CreateDirectory(Data);
            Level = Path.Combine(World, "level.dat");
            File.WriteAllBytes(Level, ModernLevel(UuidA));
            A = Make(UuidA, 12);
            B = Make(UuidB, 120);
            File.Copy(A, A + "_old");
            Ctx = WorkspaceLocator.Resolve(World);
        }
        private string Make(string id, int xp)
        {
            string path = Path.Combine(Data,id+".dat");
            var file = new List<byte>{10,0,0};
            file.AddRange(BuildPlayerPayload(id,xp,1,false,4903));
            File.WriteAllBytes(path,NbtReader.GzipBytes(file.ToArray()));
            return path;
        }
        public WorldHostSnapshot Scan() { return Svc.InspectWorld(World, Ctx); }
        public HostReplaceResult Act(string action, string target=null, WorldHostSnapshot preview=null)
        {
            AssertTrue(Enum.IsDefined(typeof(HostAction),action),"action unavailable: "+action);
            return Svc.ExecuteReplace(new HostReplaceOptions { WorldDir=World, Workspace=Ctx,
                Action=(HostAction)Enum.Parse(typeof(HostAction),action), TargetPlayerFilePath=target,
                Preview=preview ?? Scan() });
        }
        public void Expect(string id)
        {
            AssertTrue(File.ReadAllBytes(Level).SequenceEqual(ModernLevel(id)),"unexpected NBT or trailer changes");
            AssertTrue(!File.Exists(Path.Combine(World,"level.dat_old")) && !Directory.Exists(Path.Combine(World,"playerdata")),"legacy files created");
        }
        public BackupRecord Record() { return Undo.ListRecentBackups(Ctx).First(); }
    }

    private static void NewTest(string label, Action<NewWorld> body)
    {
        Run("26.x "+label,delegate { WithTemp(root=>body(new NewWorld(root))); });
    }

    private static void RunModernTests()
    {
        NewTest("scan current and guests, exclude history", w=>{
            var s=w.Scan();
            AssertEqual(2,s.Players.Count,"player count");
            AssertTrue(s.VersionWarning==null,"unexpected warning for consistent 26.2 data");
            AssertEqual(UuidA,s.HostUuid,"current binding");
            AssertEqual(12,s.HostPlayerSummary.XpLevel,"host summary");
            AssertTrue(!s.HasPlayerTag && !s.NeedsOldHostSyncPrompt && s.Errors.Count==0,"embedded host path");
        });
        NewTest("dropped data folder resolves exact world",w=>{
            AssertEqual("Test中文",WorkspaceLocator.Resolve(w.Data).InitialSelectedSave,"drop data");
            AssertEqual("Test中文",WorkspaceLocator.Resolve(Path.GetDirectoryName(w.Data)).InitialSelectedSave,"drop players");
        });
        NewTest("unbind one player, no-op twice, restore",w=>{
            File.Delete(w.B);
            var a=File.ReadAllBytes(w.A);
            var r=w.Act("Unbind");
            AssertTrue(r.Success && r.Verified,string.Join("\n",r.Log));
            w.Expect(null);
            AssertTrue(w.Act("Unbind").NoChange,"not idempotent");
            AssertEqual(1,w.Undo.ListRecentBackups(w.Ctx).Count,"extra backup");
            AssertEqual("3",w.Record().GetFirst("Schema"),"schema");
            var undo=w.Undo.RestoreBackup(w.Record());
            AssertTrue(undo.Success,undo.Message);
            w.Expect(UuidA);
            AssertTrue(File.ReadAllBytes(w.A).SequenceEqual(a),"role overwritten");
        });
        NewTest("bind, no-op, unbind, insert and undo",w=>{
            var b=File.ReadAllBytes(w.B);
            AssertTrue(w.Act("Bind",w.B).Verified,"replace");
            w.Expect(UuidB);
            AssertTrue(w.Act("Bind",w.B).NoChange,"same id");
            AssertTrue(w.Act("Unbind").Verified,"unbind");
            AssertTrue(w.Act("Bind",w.A).Verified,"insert");
            AssertTrue(w.Undo.RestoreBackup(w.Record()).Success,"restore unbound");
            AssertTrue(File.ReadAllBytes(w.B).SequenceEqual(b),"changed B");
            w.Expect(null);
        });
        NewTest("mixed or malformed worlds fail closed",w=>{
            foreach(var v in new[]{ModernLevel(UuidA,true), ModernLevel(Guid.Empty.ToString()), ModernLevel(UuidC),BuildLevelFile(UuidA,5,1,4903)})
            {
                File.WriteAllBytes(w.Level,v);
                AssertTrue(w.Scan().Errors.Count>0,"invalid reference or layout accepted");
            }
            File.WriteAllBytes(w.Level,ModernLevel(UuidA));
            var old=Directory.CreateDirectory(Path.Combine(w.World,"playerdata"));
            File.Copy(w.A,Path.Combine(old.FullName,Path.GetFileName(w.A)));
            AssertTrue(w.Scan().Errors.Count>0,"mixed folder");
        });
        NewTest("no legacy writes, changed preview blocks",w=>{
            foreach (var op in new[]{"Replace","Sync","RestoreSelf"}) AssertTrue(!w.Act(op,w.B).Success,"legacy action");
            var s=w.Scan();
            File.Delete(w.B);
            AssertTrue(!w.Act("Unbind",null,s).Success,"accepted vanished player");
            w.Expect(UuidA);
        });
        NewTest("recover failed commit and refuse stale undo",w=>{
            HostBackup.OnStep=step=>{if(step=="verify") throw new IOException("inject");};
            var r=w.Act("Unbind");
            AssertTrue(!r.Success && w.Record().GetFirst("Status")=="RolledBack","rollback");
            w.Expect(UuidA);
            HostBackup.OnStep=null;
            AssertTrue(w.Act("Unbind").Success,"retry");
            File.Delete(w.B);
            AssertTrue(!w.Undo.RestoreBackup(w.Record()).Success,"undo after role change");
            w.Expect(null);
        });
        NewTest("map locator uses new dimension tree",w=>{
            foreach(string pair in new[]{"null overworld","DIM1 the_end","DIM-1 the_nether"})
            {
                string[] p=pair.Split(' ');
                string dir=Path.Combine(w.World,"dimensions","minecraft",p[1],"region");
                Directory.CreateDirectory(dir);
                AssertEqual(dir,DimensionRegionLocator.ResolveRegionDirectory(w.World,p[0]),"incorrect dimension");
            }
        });
        NewTest("no offline generation for unverified new terrain", w=>{
            string root=w.Ctx.VersionRoot;
            SetupSimpleXaeroHost(root,"Test中文","777");
            string x=Path.Combine(root,"xaero");
            WriteFile(Path.Combine(x,"world-map","Test中文","DIM1","dimension_config.txt"),"caveModeType:1");
            string region=Path.Combine(w.World,"dimensions","minecraft","the_end","region");
            Directory.CreateDirectory(region);
            File.WriteAllBytes(Path.Combine(region,"r.0.0.mca"),new byte[12288]);
            var o=BaseH2G(x,"Test中文");
            o.EnableOfflineMcaGeneration=true;
            o.AllowIncompleteDimensions=true;
            var v=new XaeroConversionService().Validate(o);
            AssertTrue(!v.HasErrors && v.OfflineGeneratableDimensions.Count==0 &&
                v.IncompleteDimensions.Contains("DIM1") && v.Warnings.Any(x1=>x1.Contains("新版")),"unverified terrain offered for conversion");
        });
        NewTest("world selector exposes the name before long paths",w=>{
            using(var view=new HostReplaceView(w.Svc,null,null))
            {
                view.LoadWorkspace(w.Ctx,new List<string>{w.World},true);
                AssertTrue(view.WorldCombo.GetItemText(view.WorldCombo.SelectedItem).StartsWith("Test中文"),"world hidden");
            }
        });
        NewTest("full-file hash and metadata guard restore",w=>{
            AssertTrue(w.Act("Unbind").Verified,"unbind");
            var record=w.Record();
            File.WriteAllBytes(w.Level,ModernLevel(UuidB));
            AssertTrue(!w.Undo.RestoreBackup(record).Success,"allowed stale world rollback");
            w.Expect(UuidB);
            File.WriteAllBytes(w.Level,ModernLevel(null));
            File.AppendAllText(Path.Combine(record.BackupDir,"checksums.txt"),"tampered");
            AssertTrue(!w.Undo.RestoreBackup(record).Success,"ignored corrupt manifest");
            w.Expect(null);
        });
        NewTest("world lock and in-flight roster change block writes",w=>{
            string path=Path.Combine(w.World,"session.lock");
            using(File.Open(path,FileMode.Create,FileAccess.ReadWrite,FileShare.None))
                AssertTrue(!w.Act("Unbind").Success,"ignored session lock");
            HostBackup.OnStep=step=>{if(step=="intent level.dat")File.Delete(w.B);};
            AssertTrue(!w.Act("Unbind").Success,"ignored player deletion during backup");
            w.Expect(UuidA);
        });
        NewTest("interruption blocks further edits and deletion",w=>{
            string dir=Path.Combine(w.Ctx.VersionRoot,".mc-host-switcher-backups","pending");
            WriteFile(Path.Combine(dir,"backup_manifest.txt"),"Schema=3\nWorldName=Test中文\nType=HostBind\nStatus=Preparing\n");
            AssertTrue(!w.Act("Unbind").Success,"pending write ignored");
            AssertTrue(w.Record().Pending,"pending not visible");
            bool refused=false;
            try { w.Undo.DeleteBackupDirectory(w.Ctx,dir); } catch(InvalidOperationException) { refused=true; }
            AssertTrue(refused && Directory.Exists(dir),"pending deletion");
            w.Expect(UuidA);
        });
        NewTest("bad guests need acknowledgement; target must be local",w=>{
            File.WriteAllBytes(w.B,new byte[]{1,2});
            AssertTrue(!w.Act("Unbind").Success && !w.Act("Bind",w.B).Success,"bad guest");
            var s=w.Scan();
            var result=w.Svc.ExecuteReplace(new HostReplaceOptions { Action=HostAction.Unbind, WorldDir=w.World,
                Workspace=w.Ctx,Preview=s,ConfirmUnusablePlayers=true });
            AssertTrue(result.Verified,"unrelated bad guest blocks acknowledged operation");
            AssertTrue(!w.Act("Bind",Path.Combine(w.World,UuidB+".dat")).Success,"external target");
            w.Expect(null);
        });
        NewTest("standalone save and multiple players, no seed needed", w=>{
            string other=Path.Combine(w.Ctx.VersionRoot,"Independent");
            Directory.Move(w.World,other);
            var ctx=WorkspaceLocator.Resolve(other);
            var s=w.Svc.InspectWorld(other,ctx);
            var result=w.Svc.ExecuteReplace(new HostReplaceOptions {Action=HostAction.Unbind,
                Preview=s,WorldDir=other,Workspace=ctx});
            AssertTrue(result.Verified && !result.ManifestBackupDir.StartsWith(other+Path.DirectorySeparatorChar),"standalone root");
            AssertTrue(w.Undo.RestoreBackup(w.Undo.ListRecentBackups(ctx).Single()).Success,"standalone undo");
        });
        NewTest("unsupported backup cannot be restored or removed", w=>{
            string dir=Path.Combine(w.Ctx.VersionRoot,".mc-host-switcher-backups","unknown");
            WriteFile(Path.Combine(dir,"backup_manifest.txt"),"Schema=4\nWorldName=Test中文\nType=HostBind\nStatus=Complete\n");
            var b=w.Undo.InspectRecord(w.Record());
            AssertTrue(!b.CanRestore && !b.CanDelete,"unsupported record offered for deletion");
            bool refused=false;
            try { w.Undo.DeleteBackupDirectory(w.Ctx,dir); } catch(InvalidOperationException) { refused=true; }
            AssertTrue(refused && Directory.Exists(dir),"unsupported backup deleted");
        });
        NewTest("future layout allows unbind and restore without a version list",w=>{
            // Synthetic numbers deliberately outside the documented releases.
            foreach(string name in new[]{"26.5","26.6","27.1"})
            {
                byte[] original=ModernLevel(UuidA,false,9001,name);
                File.WriteAllBytes(w.Level,original);
                var s=w.Scan();
                AssertTrue(s.Errors.Count==0 && s.IsModern && s.Players.Count==2,"future world not recognized");
                AssertTrue(!string.IsNullOrEmpty(s.VersionWarning),"missing future version warning");
                AssertTrue(w.Act("Unbind").Verified,"future unbind");
                AssertTrue(w.Scan().IsModern && w.Scan().HostUuid==null,"lost layout on unbind");
                AssertTrue(w.Undo.RestoreBackup(w.Record()).Success,"future undo");
                AssertTrue(original.SequenceEqual(File.ReadAllBytes(w.Level)),"lost future metadata");
            }
        });
        NewTest("role folder alone identifies unbound world without version tags",w=>{
            File.WriteAllBytes(w.Level,ModernLevel(null,false,0));
            AssertTrue(w.Scan().IsModern && w.Scan().Errors.Count==0,"unversioned role folder");
            AssertTrue(w.Act("Bind",w.B).Verified && w.Scan().HostUuid==UuidB,"unversioned bind");
            AssertTrue(w.Undo.RestoreBackup(w.Record()).Success,"unversioned undo");
        });
        NewTest("snapshot, custom series and misleading old names remain advisory",w=>{
            File.WriteAllBytes(w.Level,ModernLevel(UuidA,false,3465,"1.20.1",true));
            AssertTrue(w.Scan().IsModern && w.Scan().Errors.Count==0,"metadata blocked reference structure");
            AssertTrue(w.Act("Bind",w.B).Verified,"snapshot bind");
        });
        NewTest("embedded layout with future version still uses legacy write and restore",w=>{
            string legacy=SetupSimpleWorld(w.Ctx.VersionRoot,"Legacy",10,10,20,0,1);
            string path=Path.Combine(legacy,"level.dat");
            File.WriteAllBytes(path,BuildLevelFile(UuidA,10,2,9001));
            var s=w.Svc.InspectWorld(legacy,w.Ctx);
            AssertTrue(!s.IsModern && s.Errors.Count==0 && s.HasPlayerTag,"future metadata overrode embedded layout");
            var r=w.Svc.ExecuteReplace(new HostReplaceOptions{WorldDir=legacy,Workspace=w.Ctx,Action=HostAction.Replace,
                Preview=s,TargetPlayerFilePath=Path.Combine(legacy,"playerdata",UuidB+".dat"),
                SyncOldHostToPlayerData=false,AllowDataVersionMismatch=true});
            AssertTrue(r.Verified && w.Undo.RestoreBackup(w.Record()).Success,"legacy write or restore blocked by version");
        });
        NewTest("version alone cannot classify an unknown storage format",w=>{
            Directory.Move(w.Data,Path.Combine(w.World,"unknown"));
            File.WriteAllBytes(w.Level,ModernLevel(null,false,4903,"26.2"));
            AssertTrue(w.Scan().Errors.Count>0,"version alone selected a format");
        });
        NewTest("inconsistent version ids do not block a valid structure", w=>{
            var raw=ModernLevel(UuidA).ToList();
            var version=new List<byte>();
            AddTagHeader(version,10,"Version");
            AddInt(version,"Id",3465);
            version.Add(0);
            raw.InsertRange(10,version);
            File.WriteAllBytes(w.Level,raw.ToArray());
            var s=w.Scan();
            AssertTrue(s.IsModern && s.Errors.Count==0 && !string.IsNullOrEmpty(s.VersionWarning),"version conflict should only warn");
        });
        NewTest("no handover of malformed current UUID or tag", w=>{
            var data=ModernLevel(UuidA);
            int start=Encoding.ASCII.GetString(data).LastIndexOf(RefName,StringComparison.Ordinal)-3;
            data[start]=7; // byte array of same encoded size
            data[start+3+RefName.Length+3]=16;
            File.WriteAllBytes(w.Level,data);
            AssertTrue(w.Scan().Errors.Count>0,"byte array accepted");
            File.WriteAllBytes(w.Level,ModernLevel(UuidA));
            File.Copy(w.B,w.A,true);
            AssertTrue(w.Scan().Errors.Count>0,"filename mismatch accepted");
        });
        NewTest("schema 3 backup protects changed player with same name", w=>{
            AssertTrue(w.Act("Unbind").Success,"initial unbind");
            var record=w.Record();
            File.AppendAllText(w.A,"tamper");
            AssertTrue(!w.Undo.RestoreBackup(record).Success,"ignored data change");
            w.Expect(null);
        });
        NewTest("gzip extra fields and trailer preserved",w=>{
            File.WriteAllBytes(w.Level,NbtReader.GzipBytes(ModernLevel(UuidA)));
            AssertTrue(w.Act("Unbind").Verified,"gzip");
            bool gz;
            AssertTrue(NbtReader.ReadNbtFile(w.Level,out gz).SequenceEqual(ModernLevel(null)) && gz,"lost data");
        });
        NewTest("account hints do not assert verified login",w=>{
            var names = w.Scan().Players.Select(p=>p.UuidVersionLabel);
            AssertTrue(!names.Any(x=>x.Contains("正版") || x.Contains("离线")),"inferred authentication");
        });
        NewTest("bad cache is surfaced and not counted as players",w=>{
            string cache=Path.Combine(w.Ctx.VersionRoot,"usercache.json");
            File.WriteAllText(cache,"[invalid");
            w.Ctx.UserCachePath=cache;
            using(var view=new HostReplaceView(w.Svc,null,null))
            {
                view.LoadWorkspace(w.Ctx,new List<string>{w.World},true);
                AssertTrue(Descendants(view).Any(c=>c.Text.Contains("缓存") && c.Text.Contains("失败")),"silent bad cache");
            }
        });
        NewTest("default action available with no selection",w=>{
            using(var view=new HostReplaceView(w.Svc,null,null))
            {
                view.LoadWorkspace(w.Ctx,new List<string>{w.World},true);
                AssertEqual(0,view.PlayerListView.SelectedItems.Count,"preselected player");
                var buttons=Descendants(view).Where(x=>x.Visible && x.Enabled).ToList();
                AssertTrue(buttons.Any(x=>x.Text.Contains("解除房主绑定")),"no default unbind");
                AssertTrue(!buttons.Any(x=>x.Text.Contains("仅同步当前房主")),"sync visible");
            }
        });
    }

    private static IEnumerable<Control> Descendants(Control c)
    {
        foreach(Control child in c.Controls)
        {
            yield return child;
            foreach(var sub in Descendants(child)) yield return sub;
        }
    }
}
