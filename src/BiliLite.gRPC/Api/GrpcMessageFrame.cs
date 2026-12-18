using System;
using System.IO;
using System.IO.Compression;

namespace BiliLite.gRPC.Api
{
    public static class GrpcMessageFrame
    {
        public static byte[] Encode(byte[] message)
        {
            var frame = new byte[checked(message.Length + 5)];
            var size = message.Length;
            frame[1] = (byte)(size >> 24);
            frame[2] = (byte)(size >> 16);
            frame[3] = (byte)(size >> 8);
            frame[4] = (byte)size;
            Buffer.BlockCopy(message, 0, frame, 5, size);
            return frame;
        }

        public static byte[] Decode(byte[] frame)
        {
            if (frame == null || frame.Length < 5) throw new FormatException("gRPC 响应缺少消息帧");
            var size = ((uint)frame[1] << 24) | ((uint)frame[2] << 16) | ((uint)frame[3] << 8) | frame[4];
            if (size > frame.Length - 5 || frame[0] > 1) throw new FormatException("gRPC 响应帧无效");
            using (var input = new MemoryStream(frame, 5, (int)size))
            using (var output = new MemoryStream())
            {
                if (frame[0] == 1)
                {
                    using (var gzip = new GZipStream(input, CompressionMode.Decompress)) gzip.CopyTo(output);
                }
                else input.CopyTo(output);
                return output.ToArray();
            }
        }
    }
}
