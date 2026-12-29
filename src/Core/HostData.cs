using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace MCHostSwitcher.Core
{
    // All offsets refer to a single immutable decompressed input, including any trailer.
    internal sealed class HostData
    {
        private readonly byte[] bytes;
        private readonly bool compressed;
        private readonly bool isWorld;
        private readonly int end;
        private int start, stop;
        private readonly int uuidPayloadStart = -1;
        private readonly int uuidMostStart = -1;
        private readonly int uuidLeastStart = -1;
        private static readonly byte[] Header = { NbtReader.TagCompound, 0, 6, 80, 108, 97, 121, 101, 114 };
        internal byte[] Player;
        internal PlayerNbtSummary Summary;
        internal int Version = -1;
        internal string Seed;
        internal string Binding, VersionName, Series;
        internal bool Snapshot, VersionConflict;
        private int referenceStart, referenceEnd;
        private const string ReferenceKey = "singleplayer_uuid";

        private HostData(byte[] raw, bool world, PlayerRecord file)
        {
            if (raw == null || raw.Length < 3) throw new IOException("文件缺失或过短。");
            isWorld = world;
            compressed = raw[0] == 31 && raw[1] == 139;
            bytes = compressed ? Inflate(raw) : raw;
            int root = NbtReader.RootPayloadStart(bytes);
            end = NbtReader.Skip(bytes, root, NbtReader.TagCompound);
            List<NbtTag> tags = NbtReader.Children(bytes, root);
            if (world)
            {
                NbtTag data = tags.SingleOrDefault(t => t.Name == "Data");
                if (data == null || data.Type != NbtReader.TagCompound) throw new IOException("level.dat 缺少有效的 Data。");
                tags = NbtReader.Children(bytes, data.Start);
                NbtTag version = tags.SingleOrDefault(t => t.Name == "DataVersion");
                if (version != null && version.Type == NbtReader.TagInt) Version = NbtReader.ReadInt(bytes, version.Start);
                NbtTag description = tags.SingleOrDefault(t => t.Name == "Version");
                if (description != null && description.Type == NbtReader.TagCompound)
                {
                    var fields = NbtReader.Children(bytes, description.Start);
                    var id = fields.SingleOrDefault(t => t.Name == "Id");
                    if (id != null && id.Type == NbtReader.TagInt && Version > 0)
                    {
                        int declared = NbtReader.ReadInt(bytes,id.Start);
                        VersionConflict = declared != Version;
                    }
                    var name = fields.SingleOrDefault(t => t.Name == "Name");
                    var series = fields.SingleOrDefault(t => t.Name == "Series");
                    var snapshot = fields.SingleOrDefault(t => t.Name == "Snapshot");
                    if (name != null && name.Type == NbtReader.TagString) VersionName = NbtReader.ReadString(bytes, name.Start);
                    if (series != null && series.Type == NbtReader.TagString) Series = NbtReader.ReadString(bytes, series.Start);
                    Snapshot = snapshot != null && snapshot.Type == NbtReader.TagByte && bytes[snapshot.Start] != 0;
                }
                var refs = tags.Where(t => t.Name == ReferenceKey).ToList();
                if (refs.Count > 1) throw new IOException("存在重复的 singleplayer_uuid，无法确定房主。");
                referenceStart = referenceEnd = data.Start;
                if (refs.Count == 1)
                {
                    NbtTag tag = refs[0];
                    if (tag.Type != NbtReader.TagIntArray || tag.End - tag.Start != 20)
                        throw new IOException("singleplayer_uuid 必须是长度为 4 的整数数组。");
                    Binding = NbtReader.UuidFromIntArray(bytes, tag.Start);
                    if (Binding == Guid.Empty.ToString()) throw new IOException("房主引用为全零 UUID。");
                    referenceStart = tag.Start - 3 - ReferenceKey.Length;
                    referenceEnd = tag.End;
                    if (tags.Any(t => t.Name == "Player")) throw new IOException("新旧房主字段同时存在，请核对世界升级状态。");
                }
                NbtTag seed = NbtReader.Find(tags, "RandomSeed");
                NbtTag settings = NbtReader.Find(tags, "WorldGenSettings");
                if (settings != null && settings.Type == NbtReader.TagCompound)
                    seed = NbtReader.Find(NbtReader.Children(bytes, settings.Start), "seed") ?? seed;
                if (seed != null && seed.Type == NbtReader.TagLong) Seed = NbtReader.ReadLong(bytes, seed.Start).ToString();
                NbtTag player = tags.SingleOrDefault(t => t.Name == "Player");
                if (player == null)
                {
                    start = stop = data.Start;
                    return;
                }
                if (player.Type != NbtReader.TagCompound) throw new IOException("无法识别原房主，Data.Player 结构错误。");
                start = player.Start;
                stop = player.End;
                tags = NbtReader.Children(bytes, start);
            }
            else
            {
                start = root;
                stop = end;
            }
            Summary = NbtReader.TryExtractPlayerSummary(bytes, tags);
            if (file != null)
            {
                file.InnerUuid = Summary.InnerUuid;
                if (!file.FileMatchesInnerUuid)
                    throw new IOException("文件名 UUID " + file.FileUuid + " 与内部 UUID " + file.InnerUuid + " 不一致，已停止。");
            }

            string problem = world ? "无法可靠识别当前房主，已停止。 " : "玩家文件不可用。 ";
            if (string.IsNullOrEmpty(Summary.InnerUuid) || Summary.InnerUuid == Guid.Empty.ToString() ||
                tags.Count(t => t.Name == "UUID" || t.Name == "UUIDMost" || t.Name == "UUIDLeast") != (Summary.IsLegacyUuid ? 2 : 1))
                throw new IOException(problem + "缺少唯一、有效的角色 UUID。");
            if (!world)
            {
                if (!Summary.IsLegacyUuid)
                {
                    NbtTag uTag = NbtReader.Find(tags, "UUID");
                    if (uTag == null || uTag.Type != NbtReader.TagIntArray || uTag.End - uTag.Start != 20)
                        throw new IOException(problem + "UUID 整数数组格式异常。");
                    uuidPayloadStart = uTag.Start + 4;
                }
                else
                {
                    NbtTag mTag = NbtReader.Find(tags, "UUIDMost");
                    NbtTag lTag = NbtReader.Find(tags, "UUIDLeast");
                    if (mTag == null || mTag.Type != NbtReader.TagLong || mTag.End - mTag.Start != 8 ||
                        lTag == null || lTag.Type != NbtReader.TagLong || lTag.End - lTag.Start != 8)
                        throw new IOException(problem + "旧版 UUIDMost/UUIDLeast 格式异常。");
                    uuidMostStart = mTag.Start;
                    uuidLeastStart = lTag.Start;
                }
            }
            NbtTag inv = NbtReader.Find(tags, "Inventory");
            if ((!Summary.HasXpLevel && !Summary.HasInventory && !Summary.HasPos) ||
                (inv != null && (!Summary.HasInventory || (Summary.InventoryCount > 0 && bytes[inv.Start] != NbtReader.TagCompound))) ||
                (Summary.HasPos && (double.IsNaN(Summary.PosX + Summary.PosY + Summary.PosZ) ||
                    double.IsInfinity(Summary.PosX + Summary.PosY + Summary.PosZ))))
                throw new IOException(problem + "缺少可信的角色字段或角色字段异常。");
            Player = new byte[stop - start];
            Buffer.BlockCopy(bytes, start, Player, 0, Player.Length);
        }

        private static byte[] Inflate(byte[] raw)
        {
            using (MemoryStream ms = new MemoryStream(raw))
            using (GZipStream gzip = new GZipStream(ms, CompressionMode.Decompress))
            using (MemoryStream output = new MemoryStream())
            {
                byte[] buffer = new byte[81920];
                int n;
                while ((n = gzip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + n > 64 * 1024 * 1024) throw new IOException("角色或世界元数据超过 64 MiB，停止解析。");
                    output.Write(buffer, 0, n);
                }
                if (BitConverter.ToUInt32(raw, raw.Length - 4) != output.Length) throw new IOException("GZip 尾部长度不符。");
                return output.ToArray();
            }
        }

        internal static HostData Level(byte[] raw) { return new HostData(raw, true, null); }
        internal static HostData PlayerFile(byte[] raw, PlayerRecord file) { return new HostData(raw, false, file); }

        internal byte[] ToPlayerFile()
        {
            return NbtReader.GzipBytes(NbtReader.Concat(new byte[] { NbtReader.TagCompound, 0, 0 }, Player));
        }

        private byte[] BuildRewrittenPlayerBytes(string targetUuid)
        {
            if (isWorld) throw new IOException("只能改写玩家 .dat 文件的内部 UUID。");
            string canonical;
            if (!NbtReader.TryNormalizeUuid(targetUuid, out canonical) || canonical == Guid.Empty.ToString())
                throw new IOException("目标 UUID 无效。");
            byte[] uuidBytes = NbtReader.UuidToBigEndianBytes(canonical);
            byte[] changed = new byte[bytes.Length];
            Buffer.BlockCopy(bytes, 0, changed, 0, bytes.Length);
            if (!Summary.IsLegacyUuid)
            {
                if (uuidPayloadStart < 0 || uuidPayloadStart + 16 > changed.Length)
                    throw new IOException("玩家文件缺少有效的整数数组 UUID 位置。");
                Buffer.BlockCopy(uuidBytes, 0, changed, uuidPayloadStart, 16);
            }
            else
            {
                if (uuidMostStart < 0 || uuidLeastStart < 0 ||
                    uuidMostStart + 8 > changed.Length || uuidLeastStart + 8 > changed.Length)
                    throw new IOException("玩家文件缺少有效的旧版 UUIDMost/UUIDLeast 位置。");
                Buffer.BlockCopy(uuidBytes, 0, changed, uuidMostStart, 8);
                Buffer.BlockCopy(uuidBytes, 8, changed, uuidLeastStart, 8);
            }
            return changed;
        }

        internal byte[] WithPlayerUuid(string targetUuid)
        {
            byte[] changed = BuildRewrittenPlayerBytes(targetUuid);
            return compressed ? NbtReader.GzipBytes(changed) : changed;
        }

        internal void VerifyPlayerUuidRewrite(byte[] raw, string targetUuid)
        {
            string canonical;
            if (!NbtReader.TryNormalizeUuid(targetUuid, out canonical) || canonical == Guid.Empty.ToString())
                throw new IOException("目标 UUID 无效。");
            HostData actual = PlayerFile(raw, null);
            byte[] expected = BuildRewrittenPlayerBytes(canonical);
            if (actual.compressed != compressed || actual.Summary == null ||
                !string.Equals(actual.Summary.InnerUuid, canonical, StringComparison.Ordinal) ||
                actual.Summary.IsLegacyUuid != Summary.IsLegacyUuid ||
                actual.end != end ||
                !NbtReader.RegionEquals(expected, 0, expected.Length, actual.bytes, 0, actual.bytes.Length))
                throw new IOException("改写后的玩家文件内部 UUID、其余 NBT 字段、压缩格式或尾部校验失败。");
        }

        internal byte[] WithPlayer(HostData source)
        {
            if (Binding != null)
                throw new IOException("新版世界不能写入 Data.Player。");
            byte[] insert = Player == null ? NbtReader.Concat(Header, source.Player) : source.Player;
            return Edit(start, stop, insert);
        }

        private byte[] ReferenceTag(string uuid)
        {
            if (uuid == null) return new byte[0];
            // UUID text follows network order, unlike Guid.ToByteArray().
            string hex = Guid.ParseExact(uuid, "D").ToString("N");
            var tag = new List<byte> { NbtReader.TagIntArray, 0, (byte)ReferenceKey.Length };
            tag.AddRange(System.Text.Encoding.ASCII.GetBytes(ReferenceKey));
            tag.AddRange(new byte[] { 0, 0, 0, 4 });
            for (int i = 0; i < hex.Length; i += 2) tag.Add(Convert.ToByte(hex.Substring(i, 2), 16));
            return tag.ToArray();
        }

        internal byte[] WithBinding(string uuid)
        {
            if (Player != null || uuid == Guid.Empty.ToString()) throw new IOException("无效的新版房主操作。");
            return Edit(referenceStart, referenceEnd, ReferenceTag(uuid));
        }

        internal void VerifyBinding(byte[] raw, string uuid)
        {
            HostData actual = Level(raw);
            int next = referenceStart + ReferenceTag(uuid).Length;
            byte[] tail = Trailer(actual.end);
            if (actual.compressed != compressed || actual.Player != null || actual.Binding != uuid ||
                actual.end != end + next - referenceEnd ||
                !NbtReader.RegionEquals(bytes, 0, referenceStart, actual.bytes, 0, referenceStart) ||
                !NbtReader.RegionEquals(bytes, referenceEnd, end - referenceEnd, actual.bytes, next, actual.end - next) ||
                !NbtReader.RegionEquals(tail, 0, tail.Length, actual.bytes, actual.end, actual.bytes.Length - actual.end))
                throw new IOException("房主引用、未编辑的 NBT 或尾部校验失败。");
        }

        private byte[] Edit(int first, int last, byte[] insert)
        {
            byte[] changed = NbtReader.ReplaceRange(bytes, first, last, insert);
            int nextEnd = end + changed.Length - bytes.Length;
            byte[] tail = Trailer(nextEnd);
            Buffer.BlockCopy(tail, 0, changed, nextEnd, tail.Length);
            return compressed ? NbtReader.GzipBytes(changed) : changed;
        }

        private byte[] Trailer(int nextEnd)
        {
            byte[] tail = new byte[bytes.Length - end];
            Buffer.BlockCopy(bytes, end, tail, 0, tail.Length);
            // Some launchers store the NBT length as the last word of an 8-byte suffix.
            if (tail.Length == 8)
            {
                byte[] length = BitConverter.GetBytes(nextEnd);
                if (BitConverter.ToInt32(tail, 4) == end) Buffer.BlockCopy(length, 0, tail, 4, 4);
                else if (NbtReader.ReadInt(tail, 4) == end)
                {
                    Array.Reverse(length);
                    Buffer.BlockCopy(length, 0, tail, 4, 4);
                }
            }
            return tail;
        }

        internal void VerifyLevel(byte[] raw, HostData expected)
        {
            HostData actual = Level(raw);
            int offset = Player == null ? Header.Length : 0;
            byte[] tail = Trailer(actual.end);
            if (actual.Player == null || actual.Summary.InnerUuid != expected.Summary.InnerUuid ||
                HostBackup.Hash(actual.Player) != HostBackup.Hash(expected.Player) ||
                !NbtReader.RegionEquals(actual.bytes, 0, actual.start - offset, bytes, 0, start) ||
                !NbtReader.RegionEquals(actual.bytes, actual.stop, actual.end - actual.stop, bytes, stop, end - stop) ||
                !NbtReader.RegionEquals(actual.bytes, actual.end, actual.bytes.Length - actual.end, tail, 0, tail.Length))
                throw new IOException("世界角色、其余标签或尾部校验失败。");
        }
    }
}
