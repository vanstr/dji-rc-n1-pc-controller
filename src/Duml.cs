using System;
using System.Collections.Generic;

namespace DjiRc
{
    /// <summary>One DUML v1 frame as sent by / to a DJI device.</summary>
    public sealed class DumlFrame
    {
        public byte Src, Dst, Type, CmdSet, CmdId;
        public ushort Seq;
        public byte[] Payload;

        public bool IsResponse { get { return (Type & 0x80) != 0; } }
        public string Key { get { return Duml.Key(CmdSet, CmdId); } }
    }

    /// <summary>
    /// DUML v1 framing:
    ///   55 | len_lo | len_hi+version | crc8 | src | dst | seq_lo | seq_hi | type | set | id | payload... | crc16_lo | crc16_hi
    /// The length is the whole frame (10 bits). CRC8 covers the first 3 bytes, CRC16 everything before it.
    /// </summary>
    public static class Duml
    {
        public const int MinFrame = 13;

        static readonly byte[] Crc8Table = BuildCrc8();
        static readonly ushort[] Crc16Table = BuildCrc16();

        static byte[] BuildCrc8()
        {
            var t = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                int c = i;
                for (int b = 0; b < 8; b++) c = (c & 1) != 0 ? (c >> 1) ^ 0x8C : c >> 1;
                t[i] = (byte)c;
            }
            return t;
        }

        static ushort[] BuildCrc16()
        {
            var t = new ushort[256];
            for (int i = 0; i < 256; i++)
            {
                int c = i;
                for (int b = 0; b < 8; b++) c = (c & 1) != 0 ? (c >> 1) ^ 0x8408 : c >> 1;
                t[i] = (ushort)c;
            }
            return t;
        }

        public static byte Crc8(byte[] d, int off, int n)
        {
            int c = 0x77;
            for (int i = 0; i < n; i++) c = Crc8Table[(d[off + i] ^ c) & 0xFF];
            return (byte)c;
        }

        public static ushort Crc16(byte[] d, int off, int n)
        {
            int v = 0x3692;
            for (int i = 0; i < n; i++) v = (v >> 8) ^ Crc16Table[(d[off + i] ^ v) & 0xFF];
            return (ushort)v;
        }

        public static byte[] Build(byte src, byte dst, ushort seq, byte type, byte set, byte id, byte[] payload)
        {
            int plen = payload == null ? 0 : payload.Length;
            int len = MinFrame + plen;
            if (len > 0x3FF) throw new ArgumentException("payload too long");
            var p = new byte[len];
            p[0] = 0x55;
            p[1] = (byte)(len & 0xFF);
            p[2] = (byte)((len >> 8) | 0x04);
            p[3] = Crc8(p, 0, 3);
            p[4] = src;
            p[5] = dst;
            p[6] = (byte)(seq & 0xFF);
            p[7] = (byte)(seq >> 8);
            p[8] = type;
            p[9] = set;
            p[10] = id;
            if (plen > 0) Buffer.BlockCopy(payload, 0, p, 11, plen);
            ushort crc = Crc16(p, 0, len - 2);
            p[len - 2] = (byte)(crc & 0xFF);
            p[len - 1] = (byte)(crc >> 8);
            return p;
        }

        public static string Key(byte set, byte id)
        {
            return set.ToString("X2") + "/" + id.ToString("X2");
        }

        public static bool TryParseKey(string s, out byte set, out byte id)
        {
            set = 0; id = 0;
            if (s == null) return false;
            string[] parts = s.Trim().Split('/');
            if (parts.Length != 2) return false;
            try
            {
                set = Convert.ToByte(parts[0], 16);
                id = Convert.ToByte(parts[1], 16);
                return true;
            }
            catch (Exception) { return false; }
        }

        public static string Hex(byte[] d)
        {
            if (d == null) return "";
            var sb = new System.Text.StringBuilder(d.Length * 3);
            for (int i = 0; i < d.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(d[i].ToString("x2"));
            }
            return sb.ToString();
        }
    }

    /// <summary>Turns a raw byte stream into frames, resynchronising after garbage.</summary>
    public sealed class DumlParser
    {
        byte[] buf = new byte[4096];
        int len;

        /// <summary>When false a frame is accepted on its header checksum alone.</summary>
        public bool Strict = true;
        public long BadBytes, Crc16Failures, GoodFrames;

        public void Feed(byte[] data, int count, List<DumlFrame> output)
        {
            if (len + count > buf.Length) Array.Resize(ref buf, Math.Max(buf.Length * 2, len + count));
            Buffer.BlockCopy(data, 0, buf, len, count);
            len += count;

            int pos = 0;
            while (true)
            {
                while (pos < len && buf[pos] != 0x55) { pos++; BadBytes++; }
                if (len - pos < 4) break;
                int flen = buf[pos + 1] | ((buf[pos + 2] & 0x03) << 8);
                if (flen < Duml.MinFrame || Duml.Crc8(buf, pos, 3) != buf[pos + 3]) { pos++; BadBytes++; continue; }
                if (len - pos < flen) break;
                int want = buf[pos + flen - 2] | (buf[pos + flen - 1] << 8);
                if (Duml.Crc16(buf, pos, flen - 2) != want)
                {
                    Crc16Failures++;
                    if (Strict) { pos++; BadBytes++; continue; }
                }
                var f = new DumlFrame();
                f.Src = buf[pos + 4];
                f.Dst = buf[pos + 5];
                f.Seq = (ushort)(buf[pos + 6] | (buf[pos + 7] << 8));
                f.Type = buf[pos + 8];
                f.CmdSet = buf[pos + 9];
                f.CmdId = buf[pos + 10];
                f.Payload = new byte[flen - Duml.MinFrame];
                Buffer.BlockCopy(buf, pos + 11, f.Payload, 0, f.Payload.Length);
                output.Add(f);
                GoodFrames++;
                pos += flen;
            }
            if (pos > 0)
            {
                Buffer.BlockCopy(buf, pos, buf, 0, len - pos);
                len -= pos;
            }
        }
    }
}
