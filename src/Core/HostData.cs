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
        private readonly int end;
        private int start, stop;
        private static readonly byte[] Header = { NbtReader.TagCompound, 0, 6, 80, 108, 97, 121, 101, 114 };
        internal byte[] Player;
        internal PlayerNbtSummary Summary;
        internal int Version = -1;
        internal string Seed;

        private HostData(byte[] raw, bool world, PlayerRecord file)
        {
            if (raw == null || raw.Length < 3) throw new IOException("文件缺失或过短。");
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

        internal byte[] WithPlayer(HostData source)
        {
            byte[] insert = Player == null ? NbtReader.Concat(Header, source.Player) : source.Player;
            byte[] changed = NbtReader.ReplaceRange(bytes, start, stop, insert);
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
