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
        NewTest("26.2 offline generation writes verified v7.8 and unknown palette fails closed", w=>{
            string root=w.Ctx.VersionRoot;
            SetupSimpleXaeroHost(root,"Test中文","777");
            string x=Path.Combine(root,"xaero");
            WriteFile(Path.Combine(x,"world-map","Test中文","DIM1","dimension_config.txt"),"caveModeType:1");
            WriteFile(Path.Combine(x,"world-map","Test中文","DIM-1","dimension_config.txt"),"caveModeType:1");
            WriteFile(Path.Combine(x,"minimap","Test中文","dim%-1","waypoints.txt"),"wp_nether");
            string endRegion=Path.Combine(w.World,"dimensions","minecraft","the_end","region");
            Directory.CreateDirectory(endRegion);
            WriteSimpleModernMca(Path.Combine(endRegion,"r.0.0.mca"),4903,"minecraft:end_stone","minecraft:the_end",false);
            string badNetherRegion=Path.Combine(w.World,"dimensions","minecraft","the_nether","region");
            Directory.CreateDirectory(badNetherRegion);
            WriteSimpleModernMca(Path.Combine(badNetherRegion,"r.0.0.mca"),9999,"minecraft:netherrack","minecraft:nether_wastes",true);
            var o=BaseH2G(x,"Test中文");
            o.OutputMode=ConversionOutputMode.CopyPreserveSource;
            o.EnableOfflineMcaGeneration=true;
            o.AllowIncompleteDimensions=true;
            var svc=new XaeroConversionService();
            var v=svc.Validate(o);
            AssertTrue(!v.HasErrors && v.OfflineGeneratableDimensions.Count==1 &&
                v.OfflineGeneratableDimensions[0].DimensionName=="DIM1" &&
                v.IncompleteDimensions.Contains("DIM-1") &&
                v.Warnings.Any(x1=>x1.Contains("解码失败")),
                "26.2 offline validation mismatch: errs=" + string.Join("; ", v.Errors.ToArray()) +
                " warns=" + string.Join("; ", v.Warnings.ToArray()) +
                " offline=" + v.OfflineGeneratableDimensions.Count);
            var r=svc.Execute(o,null);
            AssertTrue(r.Success && r.OfflineGeneratedZipCount==1,string.Join(" | ",r.Log.ToArray()));
            string zip=Path.Combine(x,"world-map",r.TargetSaveName,"DIM1","mw$777","0_0.zip");
            var vr=XaeroRegionVerifier.VerifyZip(zip);
            AssertTrue(vr.IsValid && vr.Level==RegionVerificationLevel.FullDecode &&
                vr.RawVersion==XaeroRegionWriter.V7FormatVersion && vr.LoadedTileCount==1 &&
                vr.BiomesSeen.Contains("minecraft:the_end"),"v7.8 offline readback failed");
            AssertTrue(File.Exists(Path.Combine(x,"minimap",r.TargetMinimapSaveName,"dim%-1","mw$777_1.txt")),
                "unknown palette dimension waypoints not preserved");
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
        NewTest("uuid classification and duplicate-name multi-uuid detection",w=>{
            string stdFelix = NbtReader.ComputeStandardOfflineUuid("FelixLee");
            AssertEqual("adc520f0-d029-3f3e-a2fe-9ca46f53ebee", stdFelix, "OfflinePlayer:FelixLee md5 v3");
            AssertEqual(stdFelix, HostReplaceService.ComputeStandardOfflineUuid("FelixLee"), "service offline helper");

            string pcl2Felix = "00000000-0000-3008-999a-572350fb4cd8";
            string otherV3 = "33333333-3333-3333-8333-333333333333";
            string v5Uuid = "44444444-4444-5444-8444-444444444444";

            AssertEqual("标准离线 (v3)", NbtReader.GetUuidVersionLabel(stdFelix, "FelixLee"), "standard offline label");
            AssertEqual(UuidKind.StandardOfflineV3, NbtReader.ClassifyUuid(stdFelix, "FelixLee"), "standard offline kind");
            AssertEqual("PCL2 离线 (v3)", NbtReader.GetUuidVersionLabel(pcl2Felix, "FelixLee"), "pcl2 offline label with name");
            AssertEqual("PCL2 离线 (v3)", NbtReader.GetUuidVersionLabel(pcl2Felix, null), "pcl2 offline label without name");
            AssertEqual("离线/名称哈希 (v3)", NbtReader.GetUuidVersionLabel(stdFelix, "felixlee"), "case mismatch falls back to other v3");
            AssertEqual("离线/名称哈希 (v3)", NbtReader.GetUuidVersionLabel(otherV3, "Other"), "other v3 label");
            AssertEqual("正版/随机 (v4)", NbtReader.GetUuidVersionLabel(UuidA, "Alice"), "v4 label");
            AssertTrue(NbtReader.GetUuidKindDescription(UuidA, "Alice").Contains("外置登录"), "v4 description note");
            AssertEqual("v5", NbtReader.GetUuidVersionLabel(v5Uuid, "Other"), "v5 label");
            AssertEqual("未知", NbtReader.GetUuidVersionLabel("not-a-uuid", null), "invalid uuid label");

            string f1 = Path.Combine(w.Data, stdFelix + ".dat");
            string f2 = Path.Combine(w.Data, pcl2Felix + ".dat");
            string f3 = Path.Combine(w.Data, otherV3 + ".dat");
            File.WriteAllBytes(f1, NbtReader.GzipBytes(NbtReader.Concat(new byte[]{10,0,0}, BuildPlayerPayload(stdFelix, 25, 4, false, 4903))));
            File.WriteAllBytes(f2, NbtReader.GzipBytes(NbtReader.Concat(new byte[]{10,0,0}, BuildPlayerPayload(pcl2Felix, 8, 2, false, 4903))));
            File.WriteAllBytes(f3, NbtReader.GzipBytes(NbtReader.Concat(new byte[]{10,0,0}, BuildPlayerPayload(otherV3, 3, 1, false, 4903))));
            WriteFile(Path.Combine(w.Ctx.VersionRoot, "usercache.json"),
                "[{\"name\":\"Alice\",\"uuid\":\"" + UuidA + "\"}," +
                "{\"name\":\"alice\",\"uuid\":\"" + UuidB + "\"}," +
                "{\"name\":\"FelixLee\",\"uuid\":\"" + stdFelix + "\"}," +
                "{\"name\":\"FelixLee\",\"uuid\":\"" + pcl2Felix + "\"}," +
                "{\"name\":\"SoloGuy\",\"uuid\":\"" + otherV3 + "\"}]");
            w.Ctx = WorkspaceLocator.Resolve(w.World);

            var snap = w.Scan();
            AssertEqual(0, snap.Errors.Count, "scan errors");
            var recStd = snap.Players.Single(p => p.FileUuid == stdFelix);
            var recPcl2 = snap.Players.Single(p => p.FileUuid == pcl2Felix);
            var recOther = snap.Players.Single(p => p.FileUuid == otherV3);
            var recAlice1 = snap.Players.Single(p => p.FileUuid == UuidA);
            var recAlice2 = snap.Players.Single(p => p.FileUuid == UuidB);

            AssertEqual("标准离线 (v3)", recStd.UuidVersionLabel, "record standard offline");
            AssertEqual("PCL2 离线 (v3)", recPcl2.UuidVersionLabel, "record pcl2 offline");
            AssertEqual("离线/名称哈希 (v3)", recOther.UuidVersionLabel, "record other v3");
            AssertEqual("正版/随机 (v4)", recAlice1.UuidVersionLabel, "record v4");

            AssertTrue(recStd.HasDuplicateNameMultiUuid && recStd.FormatNote().Contains("同名多UUID"), "exact dup note std");
            AssertTrue(recPcl2.HasDuplicateNameMultiUuid && recPcl2.FormatNote().Contains("同名多UUID"), "exact dup note pcl2");
            AssertTrue(recAlice1.HasDuplicateNameMultiUuid && recAlice1.HasCaseInsensitiveOnlyDuplicateName && recAlice1.FormatNote().Contains("同名多UUID"), "case-insensitive dup note A");
            AssertTrue(recAlice2.HasDuplicateNameMultiUuid && recAlice2.HasCaseInsensitiveOnlyDuplicateName && recAlice2.FormatNote().Contains("同名多UUID"), "case-insensitive dup note B");
            AssertTrue(!recOther.HasDuplicateNameMultiUuid && !recOther.FormatNote().Contains("同名多UUID"), "unique player should not have dup note");

            AssertEqual(3, w.Svc.SearchPlayers(snap.Players, "离线").Count, "search offline matches all v3 kinds");
            AssertEqual(1, w.Svc.SearchPlayers(snap.Players, "PCL2").Count, "search PCL2");
            AssertEqual(4, w.Svc.SearchPlayers(snap.Players, "同名多UUID").Count, "search dup note");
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
                AssertTrue(buttons.Any(x=>x.Text.Contains("玩家数据转换")),"player migrate button missing");
            }
        });
        RunPlayerMigrationTests();
    }

    private static byte[] BuildPlayerFileWithTrailer(string uuid, int xp, int invCount, bool legacyUuid, bool gzip, byte[] trailer)
    {
        var raw = new List<byte> { 10, 0, 0 };
        raw.AddRange(BuildPlayerPayload(uuid, xp, invCount, legacyUuid, 3465));
        if (trailer != null && trailer.Length > 0) raw.AddRange(trailer);
        byte[] arr = raw.ToArray();
        return gzip ? NbtReader.GzipBytes(arr) : arr;
    }

    private static void RunMigrationSafetyTests()
    {
        Run("Migration refuses stale host source until sync", () => WithTemp(root =>
        {
            string world = SetupSimpleWorld(root, "Stale", 95, 12, 77, 100, 10);
            var ctx = WorkspaceLocator.Resolve(world);
            var svc = new HostReplaceService();
            var opt = new PlayerMigrateOptions { WorldDir = world, Workspace = ctx,
                SourcePlayerFilePath = Path.Combine(world, "playerdata", UuidA + ".dat"),
                TargetUuid = UuidC, Preview = svc.InspectWorld(world, ctx) };
            AssertTrue(!svc.ExecutePlayerMigration(opt).Success &&
                !File.Exists(Path.Combine(world, "playerdata", UuidC + ".dat")), "copied stale host");
            AssertTrue(svc.SyncCurrentHostToPlayerData(world, ctx, null).Success, "sync failed");
            opt.Preview = svc.InspectWorld(world, ctx);
            AssertTrue(svc.ExecutePlayerMigration(opt).Verified, "synced host should be copyable");
            AssertEqual(95, svc.InspectWorld(world, ctx).Players.Single(p => p.FileUuid == UuidC).XpLevel, "host XP");
        }));

        Run("Migration refuses legacy host target with or without dat", () => WithTemp(root =>
        {
            string world = SetupSimpleWorld(root, "Bound", 95, 12, 77, 100, 10);
            var ctx = WorkspaceLocator.Resolve(world);
            var svc = new HostReplaceService();
            string host = Path.Combine(world, "playerdata", UuidA + ".dat");
            string guest = Path.Combine(world, "playerdata", UuidB + ".dat");
            byte[] before = File.ReadAllBytes(host);
            foreach (bool missing in new[] { false, true })
            {
                if (missing) File.Delete(host);
                var opt = new PlayerMigrateOptions { WorldDir = world, Workspace = ctx,
                    SourcePlayerFilePath = guest, TargetUuid = UuidA, RemoveSourceFiles = true,
                    Preview = svc.InspectWorld(world, ctx) };
                AssertTrue(!svc.ExecutePlayerMigration(opt).Success && File.Exists(guest), "removed guest");
                AssertTrue(missing ? !File.Exists(host) : before.SequenceEqual(File.ReadAllBytes(host)), "host changed");
            }
        }));

        Run("Migration dialog blocks manual host target and mismatched source", () => WithTemp(root =>
        {
            string world = SetupSimpleWorld(root, "Dialog", 95, 12, 77, 10, 100);
            var snap = new HostReplaceService().InspectWorld(world, WorkspaceLocator.Resolve(world));
            foreach (var player in snap.Players)
            using (var dlg = new PlayerMigrateDialog(snap, player))
            {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var input = (ModernTextBox)dlg.GetType().GetField("manualUuidBox", flags).GetValue(dlg);
                input.Text = player.IsCurrentHost ? UuidC : UuidA;
                var confirm = (Control)dlg.GetType().GetField("confirmBtn", flags).GetValue(dlg);
                AssertTrue(dlg.TargetUuid == null && !confirm.Enabled, "unsafe plan enabled");
                input.Text = UuidC;
                AssertEqual(!player.IsCurrentHost, dlg.TargetUuid == UuidC, "safe target availability");
                AssertEqual(!player.IsCurrentHost, confirm.Enabled, "confirmation availability");
            }
        }));

        Run("Migration blocks new orphan stats after legacy preview", () => WithTemp(root =>
        {
            string world = SetupSimpleWorld(root, "Stats", 95, 12, 77, 100, 10);
            var ctx = WorkspaceLocator.Resolve(world);
            var svc = new HostReplaceService();
            var opt = new PlayerMigrateOptions { WorldDir = world, Workspace = ctx,
                SourcePlayerFilePath = Path.Combine(world, "playerdata", UuidB + ".dat"),
                TargetUuid = UuidC, Preview = svc.InspectWorld(world, ctx) };
            string stats = Path.Combine(world, "stats", UuidC + ".json");
            WriteFile(stats, "{\"new\":1}");
            AssertTrue(!svc.ExecutePlayerMigration(opt).Success, "new stats cleared");
            AssertEqual("{\"new\":1}", File.ReadAllText(stats), "stats changed");
            AssertTrue(!File.Exists(Path.Combine(world, "playerdata", UuidC + ".dat")), "created target");
        }));

        NewTest("Migration preserves modern host targeting and undo", w =>
        {
            var opt = new PlayerMigrateOptions { WorldDir = w.World, Workspace = w.Ctx,
                SourcePlayerFilePath = w.B, TargetUuid = UuidA, Preview = w.Scan() };
            AssertTrue(w.Svc.ExecutePlayerMigration(opt).Verified, "modern host target rejected");
            AssertEqual(120, w.Scan().HostPlayerSummary.XpLevel, "bound player not updated");
            AssertTrue(w.Undo.RestoreBackup(w.Record()).Success, "modern host undo failed");
            AssertEqual(12, w.Scan().HostPlayerSummary.XpLevel, "original host not restored");
        });

        NewTest("Migration refuses unreadable orphan stats", w =>
        {
            string stats = Path.Combine(w.World, "players", "stats", UuidC + ".json");
            WriteFile(stats, "{}");
            var opt = new PlayerMigrateOptions { WorldDir = w.World, Workspace = w.Ctx,
                SourcePlayerFilePath = w.B, TargetUuid = UuidC };
            using (File.Open(stats, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                opt.Preview = w.Scan();
                AssertTrue(!w.Svc.ExecutePlayerMigration(opt).Success, "locked stats accepted");
            }
            AssertTrue(!w.Svc.ExecutePlayerMigration(opt).Success, "unverified preview accepted after unlock");
            AssertEqual("{}", File.ReadAllText(stats), "unreadable stats changed");
        });

        NewTest("Migration checks orphan advancement changes, deletion, cleanup and undo", w =>
        {
            string adv = Path.Combine(w.World, "players", "advancements", UuidC + ".json");
            WriteFile(adv, "{\"a\":1}");
            var opt = new PlayerMigrateOptions { WorldDir = w.World, Workspace = w.Ctx,
                SourcePlayerFilePath = w.B, TargetUuid = UuidC, Preview = w.Scan() };
            WriteFile(adv, "{\"a\":2}");
            AssertTrue(!w.Svc.ExecutePlayerMigration(opt).Success, "changed advancement accepted");
            AssertEqual("{\"a\":2}", File.ReadAllText(adv), "changed advancement lost");
            File.Delete(adv);
            AssertTrue(!w.Svc.ExecutePlayerMigration(opt).Success, "deleted advancement accepted");
            WriteFile(adv, "{\"a\":2}");
            opt.Preview = w.Scan();
            var res = w.Svc.ExecutePlayerMigration(opt);
            AssertTrue(res.Verified && res.AdvancementsClearedStale && !File.Exists(adv), "fresh preview failed");
            AssertTrue(w.Undo.RestoreBackup(w.Record()).Success, "orphan undo failed");
            AssertEqual("{\"a\":2}", File.ReadAllText(adv), "restored wrong content");
        });
    }

    private static void RunPlayerMigrationTests()
    {
        RunMigrationSafetyTests();
        Run("PlayerMigrate legacy copy + advancements/stats + gzip/trailer + undo", delegate
        {
            WithTemp(delegate(string root)
            {
                string world = SetupSimpleWorld(root, "LegacyMig", 40, 40, 77, 10, 20);
                byte[] trailer = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
                string srcPath = Path.Combine(world, "playerdata", UuidB + ".dat");
                byte[] srcOrig = BuildPlayerFileWithTrailer(UuidB, 77, 6, false, true, trailer);
                File.WriteAllBytes(srcPath, srcOrig);
                string srcAdv = Path.Combine(world, "advancements", UuidB + ".json");
                string srcStat = Path.Combine(world, "stats", UuidB + ".json");
                WriteFile(srcAdv, "{\"minecraft:story/root\":{\"done\":true}}");
                WriteFile(srcStat, "{\"stats\":{\"minecraft:custom\":{\"minecraft:play_time\":1234}}}");
                byte[] levelOrig = File.ReadAllBytes(Path.Combine(world, "level.dat"));

                string targetUuid = NbtReader.ComputeStandardOfflineUuid("FelixLee");
                string targetRawInput = targetUuid.Replace("-", "").ToUpperInvariant();
                var ctx = WorkspaceLocator.Resolve(world);
                var svc = new HostReplaceService();
                var undo = new BackupRestoreService();
                var snap = svc.InspectWorld(world, ctx);
                AssertTrue(snap.Players.Single(p => p.FileUuid == UuidB).HasAdvancements, "src has adv");
                AssertTrue(snap.Players.Single(p => p.FileUuid == UuidB).HasStats, "src has stats");

                var res = svc.ExecutePlayerMigration(new PlayerMigrateOptions
                {
                    WorldDir = world,
                    SourcePlayerFilePath = srcPath,
                    TargetUuid = targetRawInput,
                    RemoveSourceFiles = false,
                    Preview = snap,
                    Workspace = ctx
                });
                AssertTrue(res.Success && res.Verified, string.Join("\n", res.Log.ToArray()));
                AssertEqual(targetUuid, res.TargetUuid, "normalized target uuid");
                AssertTrue(res.AdvancementsSynced && res.StatsSynced && !res.RemoveSourcePerformed, "sync flags");

                string dstPath = Path.Combine(world, "playerdata", targetUuid + ".dat");
                string dstAdv = Path.Combine(world, "advancements", targetUuid + ".json");
                string dstStat = Path.Combine(world, "stats", targetUuid + ".json");
                AssertTrue(File.Exists(dstPath) && File.Exists(dstAdv) && File.Exists(dstStat), "dst files created");
                AssertTrue(File.ReadAllBytes(srcPath).SequenceEqual(srcOrig), "source .dat preserved");
                AssertTrue(File.Exists(srcAdv) && File.Exists(srcStat), "source adv/stats preserved");
                AssertTrue(File.ReadAllBytes(Path.Combine(world, "level.dat")).SequenceEqual(levelOrig), "level.dat untouched");

                bool gz;
                byte[] dstDecomp = NbtReader.ReadNbtFile(dstPath, out gz);
                AssertTrue(gz, "gzip preserved");
                AssertTrue(NbtReader.RegionEquals(dstDecomp, dstDecomp.Length - 4, 4, trailer, 0, 4), "trailer preserved");
                var dstRec = svc.InspectWorld(world, ctx).Players.Single(p => p.FileUuid == targetUuid);
                AssertEqual(targetUuid, dstRec.InnerUuid, "inner uuid rewritten");
                AssertEqual(77, dstRec.XpLevel, "xp preserved");
                AssertEqual(6, dstRec.InventoryCount, "inventory preserved");
                AssertEqual(File.ReadAllText(srcAdv), File.ReadAllText(dstAdv), "adv synced");
                AssertEqual(File.ReadAllText(srcStat), File.ReadAllText(dstStat), "stats synced");

                var rec = undo.ListRecentBackups(ctx).Single();
                AssertEqual(BackupRecordType.PlayerMigrate, rec.Type, "backup type");
                AssertEqual("4", rec.GetFirst("Schema"), "schema 4");
                AssertTrue(undo.InspectRecord(rec).CanRestore, "restorable");
                var rr = undo.RestoreBackup(rec);
                AssertTrue(rr.Success, rr.Message);
                AssertTrue(!File.Exists(dstPath) && !File.Exists(dstAdv) && !File.Exists(dstStat), "new dst removed on undo");
                AssertTrue(File.ReadAllBytes(srcPath).SequenceEqual(srcOrig), "src intact after undo");
            });
        });

        Run("PlayerMigrate legacy overwrite target + stale cleanup + remove source + undo", delegate
        {
            WithTemp(delegate(string root)
            {
                string world = SetupSimpleWorld(root, "LegacyOver", 40, 40, 88, 10, 20);
                string dstUuid = "00000000-0000-3008-999a-572350fb4cd8";
                string srcPath = Path.Combine(world, "playerdata", UuidB + ".dat");
                string dstPath = Path.Combine(world, "playerdata", dstUuid + ".dat");
                byte[] dstOrig = BuildPlayerFile(dstUuid, 5, 1, false);
                File.WriteAllBytes(dstPath, dstOrig);
                byte[] srcOrig = File.ReadAllBytes(srcPath);

                string srcAdv = Path.Combine(world, "advancements", UuidB + ".json");
                string dstAdv = Path.Combine(world, "advancements", dstUuid + ".json");
                string dstStat = Path.Combine(world, "stats", dstUuid + ".json");
                WriteFile(srcAdv, "{\"new\":\"adv\"}");
                WriteFile(dstAdv, "{\"old\":\"adv\"}");
                WriteFile(dstStat, "{\"old\":\"stat\"}");

                var ctx = WorkspaceLocator.Resolve(world);
                var svc = new HostReplaceService();
                var undo = new BackupRestoreService();
                var snap = svc.InspectWorld(world, ctx);

                var res = svc.ExecutePlayerMigration(new PlayerMigrateOptions
                {
                    WorldDir = world,
                    SourcePlayerFilePath = srcPath,
                    TargetUuid = dstUuid,
                    RemoveSourceFiles = true,
                    Preview = snap,
                    Workspace = ctx
                });
                AssertTrue(res.Success && res.Verified && res.TargetExisted && res.RemoveSourcePerformed, string.Join("\n", res.Log.ToArray()));
                AssertTrue(res.AdvancementsSynced && res.StatsClearedStale && !res.StatsSynced, "stale stat cleared");
                AssertTrue(!File.Exists(srcPath) && !File.Exists(srcAdv), "source removed");
                AssertEqual("{\"new\":\"adv\"}", File.ReadAllText(dstAdv), "dst adv overwritten");
                AssertTrue(!File.Exists(dstStat), "stale dst stat removed");
                AssertEqual(88, svc.InspectWorld(world, ctx).Players.Single(p => p.FileUuid == dstUuid).XpLevel, "dst xp updated");

                var rr = undo.RestoreBackup(undo.ListRecentBackups(ctx).Single());
                AssertTrue(rr.Success, rr.Message);
                AssertTrue(File.ReadAllBytes(srcPath).SequenceEqual(srcOrig), "src restored");
                AssertEqual("{\"new\":\"adv\"}", File.ReadAllText(srcAdv), "src adv restored");
                AssertTrue(File.ReadAllBytes(dstPath).SequenceEqual(dstOrig), "dst original restored");
                AssertEqual("{\"old\":\"adv\"}", File.ReadAllText(dstAdv), "dst old adv restored");
                AssertEqual("{\"old\":\"stat\"}", File.ReadAllText(dstStat), "dst old stat restored");
            });
        });

        Run("PlayerMigrate legacy UUIDMost/UUIDLeast uncompressed + trailer preserved", delegate
        {
            WithTemp(delegate(string root)
            {
                string world = SetupSimpleWorld(root, "OldNbt", 10, 10, 20, 10, 20);
                string srcPath = Path.Combine(world, "playerdata", UuidB + ".dat");
                byte[] trailer = new byte[] { 1, 2, 3, 4, 5 };
                File.WriteAllBytes(srcPath, BuildPlayerFileWithTrailer(UuidB, 42, 3, true, false, trailer));

                string targetUuid = NbtReader.ComputeStandardOfflineUuid("OldPlayer");
                var ctx = WorkspaceLocator.Resolve(world);
                var svc = new HostReplaceService();
                var res = svc.ExecutePlayerMigration(new PlayerMigrateOptions
                {
                    WorldDir = world,
                    SourcePlayerFilePath = srcPath,
                    TargetUuid = targetUuid,
                    RemoveSourceFiles = false,
                    Preview = svc.InspectWorld(world, ctx),
                    Workspace = ctx
                });
                AssertTrue(res.Success && res.Verified, string.Join("\n", res.Log.ToArray()));
                string dstPath = Path.Combine(world, "playerdata", targetUuid + ".dat");
                bool gz;
                byte[] dstBytes = NbtReader.ReadNbtFile(dstPath, out gz);
                AssertTrue(!gz, "uncompressed preserved");
                AssertTrue(NbtReader.RegionEquals(dstBytes, dstBytes.Length - 5, 5, trailer, 0, 5), "trailer preserved");
                var dstRec = svc.InspectWorld(world, ctx).Players.Single(p => p.FileUuid == targetUuid);
                AssertTrue(dstRec.IsLegacyUuid && dstRec.InnerUuid == targetUuid && dstRec.XpLevel == 42, "legacy uuid rewritten");
            });
        });

        NewTest("PlayerMigrate 26.1+ modern layout copy, remove-source, and undo", w =>
        {
            string srcAdv = Path.Combine(w.World, "players", "advancements", UuidB + ".json");
            string srcStat = Path.Combine(w.World, "players", "stats", UuidB + ".json");
            WriteFile(srcAdv, "{\"modern\":\"adv\"}");
            WriteFile(srcStat, "{\"modern\":\"stat\"}");
            byte[] srcOrig = File.ReadAllBytes(w.B);
            string targetUuid = NbtReader.ComputeStandardOfflineUuid("ModernUser");

            var res = w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
            {
                WorldDir = w.World,
                SourcePlayerFilePath = w.B,
                TargetUuid = targetUuid,
                RemoveSourceFiles = true,
                Preview = w.Scan(),
                Workspace = w.Ctx
            });
            AssertTrue(res.Success && res.Verified, string.Join("\n", res.Log.ToArray()));

            string dstDat = Path.Combine(w.World, "players", "data", targetUuid + ".dat");
            string dstAdv = Path.Combine(w.World, "players", "advancements", targetUuid + ".json");
            string dstStat = Path.Combine(w.World, "players", "stats", targetUuid + ".json");
            AssertTrue(File.Exists(dstDat) && File.Exists(dstAdv) && File.Exists(dstStat), "26.1+ target created");
            AssertTrue(!File.Exists(w.B) && !File.Exists(srcAdv) && !File.Exists(srcStat), "26.1+ source removed");
            AssertEqual("{\"modern\":\"adv\"}", File.ReadAllText(dstAdv), "26.1+ adv synced");
            AssertEqual("{\"modern\":\"stat\"}", File.ReadAllText(dstStat), "26.1+ stat synced");
            AssertEqual(120, w.Scan().Players.Single(p => p.FileUuid == targetUuid).XpLevel, "26.1+ xp preserved");
            w.Expect(UuidA);

            var rr = w.Undo.RestoreBackup(w.Record());
            AssertTrue(rr.Success, rr.Message);
            AssertTrue(!File.Exists(dstDat) && !File.Exists(dstAdv) && !File.Exists(dstStat), "26.1+ target removed on undo");
            AssertTrue(File.ReadAllBytes(w.B).SequenceEqual(srcOrig), "26.1+ source restored");
            AssertEqual("{\"modern\":\"adv\"}", File.ReadAllText(srcAdv), "26.1+ src adv restored");
            AssertEqual("{\"modern\":\"stat\"}", File.ReadAllText(srcStat), "26.1+ src stat restored");
        });

        NewTest("PlayerMigrate guards: same/invalid UUID, bound host removal, lock, drift, rollback, tamper", w =>
        {
            // Same / invalid / zero UUID refused
            AssertTrue(!w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = UuidB, Workspace = w.Ctx }).Success, "same uuid accepted");
            AssertTrue(!w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = "bad-uuid", Workspace = w.Ctx }).Success, "bad uuid accepted");
            AssertTrue(!w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = Guid.Empty.ToString(), Workspace = w.Ctx }).Success, "zero uuid accepted");

            // Removing bound host refused in 26.1+, copy mode on bound host allowed
            AssertTrue(!w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.A, TargetUuid = UuidC, RemoveSourceFiles = true, Workspace = w.Ctx }).Success, "allowed removing modern bound host");
            AssertTrue(File.Exists(w.A), "bound host file must remain");

            // Also test legacy bound host removal guard
            string legWorld = SetupSimpleWorld(w.Ctx.VersionRoot, "LegGuard", 10, 10, 20, 10, 20);
            AssertTrue(!w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
            {
                WorldDir = legWorld,
                SourcePlayerFilePath = Path.Combine(legWorld, "playerdata", UuidA + ".dat"),
                TargetUuid = UuidC,
                RemoveSourceFiles = true,
                Workspace = w.Ctx
            }).Success, "allowed removing legacy bound host");

            // Copy mode from bound host succeeds
            var copyHost = w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.A, TargetUuid = UuidC, RemoveSourceFiles = false, Workspace = w.Ctx });
            AssertTrue(copyHost.Success && copyHost.Verified && File.Exists(w.A), "copy from bound host failed");
            AssertTrue(w.Undo.RestoreBackup(w.Record()).Success, "undo copy from bound host");

            // session.lock blocks migration
            string lockPath = Path.Combine(w.World, "session.lock");
            using (File.Open(lockPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                AssertTrue(!w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                    { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = UuidC, Workspace = w.Ctx }).Success, "ignored session.lock");
            }

            // Stale preview blocks migration
            var staleSnap = w.Scan();
            WriteFile(Path.Combine(w.World, "players", "advancements", UuidB + ".json"), "{\"changed\":true}");
            AssertTrue(!w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = UuidC, Preview = staleSnap, Workspace = w.Ctx }).Success, "ignored preview drift");

            // Mid-commit fault BEFORE source removal (verify-target) rolls back cleanly
            byte[] bOrig = File.ReadAllBytes(w.B);
            HostBackup.OnStep = step => { if (step == "verify-target") throw new IOException("inject-before-remove"); };
            var f1 = w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = UuidC, RemoveSourceFiles = true, Workspace = w.Ctx });
            HostBackup.OnStep = null;
            AssertTrue(!f1.Success && w.Record().GetFirst("Status") == "RolledBack", "verify-target rollback");
            AssertTrue(File.ReadAllBytes(w.B).SequenceEqual(bOrig) && !File.Exists(Path.Combine(w.Data, UuidC + ".dat")), "verify-target files intact");

            // Mid-commit fault AFTER source removal (verify) rolls back BOTH source and target
            HostBackup.OnStep = step => { if (step == "verify") throw new IOException("inject-verify"); };
            var f2 = w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = UuidC, RemoveSourceFiles = true, Workspace = w.Ctx });
            HostBackup.OnStep = null;
            AssertTrue(!f2.Success && w.Record().GetFirst("Status") == "RolledBack", "verify rollback");
            AssertTrue(File.ReadAllBytes(w.B).SequenceEqual(bOrig) && !File.Exists(Path.Combine(w.Data, UuidC + ".dat")), "verify files restored");

            // Tampering after successful migration blocks undo
            var ok = w.Svc.ExecutePlayerMigration(new PlayerMigrateOptions
                { WorldDir = w.World, SourcePlayerFilePath = w.B, TargetUuid = UuidC, RemoveSourceFiles = false, Workspace = w.Ctx });
            AssertTrue(ok.Success && ok.Verified, "clean migrate");
            var rec = w.Record();
            string dstAdv = Path.Combine(w.World, "players", "advancements", UuidC + ".json");
            File.AppendAllText(dstAdv, "tamper");
            AssertTrue(!w.Undo.RestoreBackup(rec).Success, "allowed undo after target adv tamper");
            File.WriteAllText(dstAdv, "{\"changed\":true}");
            File.AppendAllText(Path.Combine(rec.BackupDir, "checksums.txt"), "tamper");
            AssertTrue(!w.Undo.RestoreBackup(rec).Success, "allowed undo after checksum tamper");
        });

        NewTest("PlayerMigrateDialog instantiates cleanly with players", w =>
        {
            var snap = w.Scan();
            using (var dlg = new PlayerMigrateDialog(snap, snap.Players[0]))
            {
                AssertTrue(dlg.SelectedSource != null, "source initialized");
                AssertTrue(!dlg.RemoveSourceFiles, "remove source must default unchecked");
            }
        });
    }

    private static void WriteSimpleModernMca(string mcaPath, int dataVersion, string blockId, string biomeId, bool corruptPalette)
    {
        var b = new List<byte>();
        AddTagHeader(b, 10, "");
        AddInt(b, "DataVersion", dataVersion);
        AddInt(b, "xPos", 0);
        AddInt(b, "zPos", 0);
        AddInt(b, "yPos", 0);
        AddString(b, "Status", "minecraft:full");
        AddTagHeader(b, 9, "sections");
        b.Add(10); WriteIntBE(b, 1);
        AddTagHeader(b, 1, "Y"); b.Add(4);
        AddTagHeader(b, 10, "block_states");
        AddTagHeader(b, 9, "palette");
        if (corruptPalette)
        {
            b.Add(3); WriteIntBE(b, 1); WriteIntBE(b, 42);
        }
        else
        {
            b.Add(10); WriteIntBE(b, 1);
            AddString(b, "Name", blockId);
            b.Add(0);
        }
        b.Add(0);
        AddTagHeader(b, 10, "biomes");
        AddTagHeader(b, 9, "palette");
        b.Add(8); WriteIntBE(b, 1);
        byte[] bm = Encoding.UTF8.GetBytes(biomeId);
        b.Add((byte)(bm.Length >> 8)); b.Add((byte)bm.Length);
        b.AddRange(bm);
        b.Add(0);
        b.Add(0);
        b.Add(0);

        byte[] chunkBytes = b.ToArray();
        int sectors = (chunkBytes.Length + 5 + 4095) / 4096;
        using (var fs = File.Create(mcaPath))
        {
            var hdr = new List<byte>();
            WriteIntBE(hdr, (2 << 8) | sectors);
            fs.Write(hdr.ToArray(), 0, 4);
            fs.Position = 8192;
            var len = new List<byte>();
            WriteIntBE(len, chunkBytes.Length + 1);
            fs.Write(len.ToArray(), 0, 4);
            fs.WriteByte(3);
            fs.Write(chunkBytes, 0, chunkBytes.Length);
            fs.SetLength((2 + sectors) * 4096);
        }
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
