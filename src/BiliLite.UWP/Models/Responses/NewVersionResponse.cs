using Newtonsoft.Json;
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

namespace BiliLite.Models.Responses
{
    internal sealed class NewVersionResponse
    {
        private const string Repository = "Yizuka17/BiliUWP-Lite";
        public const string Latest = "https://api.github.com/repos/" + Repository + "/releases/latest";
        public const string Releases = "https://github.com/" + Repository + "/releases";

        [JsonProperty("tag_name")] public string Tag { get; set; }
        [JsonProperty("body")] public string Notes { get; set; }
        [JsonProperty("assets")] public UpdateAsset[] Assets { get; set; }

        public Version ParseVersion()
        {
            if (Tag == null || !Version.TryParse(Tag.TrimStart('v', 'V'), out var version) || version.Build < 0 ||
                (Tag != "v" + version && Tag != "V" + version && Tag != version.ToString()))
                throw new InvalidDataException("无法识别发布版本。");
            // GitHub 可使用三段版本号，MSIX 的文件名、清单和系统版本均为四段。
            return version.Revision < 0 ? new Version(version.Major, version.Minor, version.Build, 0) : version;
        }

        public UpdateAsset FindPackage(string architecture)
        {
            var fileName = $"BiliLite_{ParseVersion()}_{architecture}.msix";
            var url = $"{Releases}/download/{Tag}/{fileName}";
            return Assets?.FirstOrDefault(asset => asset != null && asset.Name == fileName && asset.Url == url &&
                asset.Size > 0 && asset.Size <= 1024L * 1024 * 1024 && asset.Digest?.Length == 71 &&
                asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && asset.Digest.Skip(7).All(Uri.IsHexDigit));
        }
    }

    internal sealed class UpdateAsset
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("browser_download_url")] public string Url { get; set; }
        [JsonProperty("size")] public long Size { get; set; }
        [JsonProperty("digest")] public string Digest { get; set; }

        // Windows 部署服务负责验证签名和信任链。这里另行核对发布附件和应用身份。
        public void Verify(Stream stream, string name, string publisher, string architecture, Version version)
        {
            if (stream.Length != Size) throw new InvalidDataException("安装包大小不符。");
            using var sha = SHA256.Create();
            var digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (!string.Equals(digest, Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("安装包 SHA-256 校验失败。");

            stream.Position = 0;
            using var package = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var manifest = package.GetEntry("AppxManifest.xml");
            if (manifest == null || package.GetEntry("AppxSignature.p7x") == null)
                throw new InvalidDataException("安装包缺少清单或签名。");
            using var data = manifest.Open();
            using var reader = XmlReader.Create(data, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 1024 * 1024
            });
            XNamespace ns = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
            var identity = XDocument.Load(reader).Element(ns + "Package")?.Element(ns + "Identity");
            if (identity == null || (string)identity.Attribute("Name") != name ||
                (string)identity.Attribute("Publisher") != publisher ||
                (string)identity.Attribute("Version") != version.ToString() ||
                !string.Equals((string)identity.Attribute("ProcessorArchitecture"), architecture, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("安装包与当前应用、发布者、架构或目标版本不匹配。");
        }
    }
}
