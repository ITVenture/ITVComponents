using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ITVComponents.Helpers;
using ITVComponents.Logging;
using PdfSharp.Fonts;

namespace ITVComponents.SimpleReporting.PdfSharp.Fonts
{
    /// <summary>
    /// Font resolver for PDFsharp that resolves fonts from TrueType/OpenType files in registered directories
    /// (comparable to the FontFactory used by the iTextSharp based generator).
    /// </summary>
    /// <remarks>
    /// PDFsharp allows only one global font resolver per process, which must be set before the first font is used.
    /// Use <see cref="Instance"/> and register additional directories on it. Font collections (.ttc) are not supported.
    /// </remarks>
    public sealed class DirectoryFontResolver : IFontResolver
    {
        // measurement and rendering both use this resolver, so the fallback only has to look similar: Arial or a metric-compatible font first (Liberation Sans on linux)
        private static readonly string[] FallbackFamilies = { "arial", "liberation sans", "dejavu sans", "segoe ui", "microsoft sans serif" };

        private readonly object sync = new object();

        private readonly HashSet<string> registeredDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, FontFamilyFiles> families = new Dictionary<string, FontFamilyFiles>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> facePaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, byte[]> fontData = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        private readonly HashSet<string> reportedMissingFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private DirectoryFontResolver()
        {
        }

        /// <summary>
        /// Gets the process-wide resolver instance
        /// </summary>
        public static DirectoryFontResolver Instance { get; } = new DirectoryFontResolver();

        /// <summary>
        /// Registers the system font directories (machine-wide and, on windows, per-user installed fonts)
        /// </summary>
        public void RegisterSystemDirectories()
        {
            var systemFonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            if (!string.IsNullOrEmpty(systemFonts))
            {
                RegisterDirectory(systemFonts, true);
            }

            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                RegisterDirectory(Path.Combine(localAppData, "Microsoft", "Windows", "Fonts"), true);
            }

            RegisterDirectory("/usr/share/fonts", true);
            RegisterDirectory("/usr/local/share/fonts", true);
        }

        /// <summary>
        /// Registers all font files of the given directory. Directories that were already registered are skipped
        /// </summary>
        /// <param name="directory">the directory containing font files</param>
        /// <param name="recursive">indicates whether to include sub-directories</param>
        public void RegisterDirectory(string directory, bool recursive)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return;
            }

            lock (sync)
            {
                if (!registeredDirectories.Add(Path.GetFullPath(directory)))
                {
                    return;
                }

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(directory, "*.*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                        .Where(n => n.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                }
                catch (Exception ex)
                {
                    LogEnvironment.LogEvent($"Unable to enumerate font directory {directory}: {ex.OutlineException()}", LogSeverity.Warning);
                    return;
                }

                foreach (var file in files)
                {
                    RegisterFontFile(file);
                }
            }
        }

        /// <summary>
        /// Registers a single TrueType/OpenType font file
        /// </summary>
        /// <param name="fileName">the font file</param>
        public void RegisterFontFile(string fileName)
        {
            lock (sync)
            {
                string familyName;
                bool bold, italic;
                try
                {
                    if (!TryReadFontInfo(fileName, out familyName, out bold, out italic))
                    {
                        LogEnvironment.LogEvent($"Font file {fileName} is skipped because it has no readable family name.", LogSeverity.Report);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    LogEnvironment.LogEvent($"Unable to read font file {fileName}: {ex.OutlineException()}", LogSeverity.Warning);
                    return;
                }

                FontFamilyFiles family;
                if (!families.TryGetValue(familyName, out family))
                {
                    family = new FontFamilyFiles(familyName);
                    families.Add(familyName, family);
                }

                var faceName = family.SetFace(bold, italic, fileName);
                if (faceName != null)
                {
                    facePaths[faceName] = fileName;
                }
            }
        }

        /// <summary>
        /// Converts a specified font family name and style to a face name that is later passed to GetFont
        /// </summary>
        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic)
        {
            lock (sync)
            {
                FontFamilyFiles family;
                if (string.IsNullOrEmpty(familyName) || !families.TryGetValue(familyName, out family))
                {
                    family = FallbackFamilies.Select(n => families.TryGetValue(n, out var f) ? f : null).FirstOrDefault(n => n != null)
                             ?? families.Values.FirstOrDefault();
                    if (family == null)
                    {
                        LogEnvironment.LogEvent($"Font '{familyName}' can not be resolved because no fonts are registered.", LogSeverity.Error);
                        return null;
                    }

                    if (reportedMissingFamilies.Add(familyName ?? string.Empty))
                    {
                        LogEnvironment.LogEvent($"Font '{familyName}' was not found in the registered font directories. Using '{family.FamilyName}' instead.", LogSeverity.Warning);
                    }
                }

                bool simulateBold, simulateItalic;
                var face = family.GetBestFace(isBold, isItalic, out simulateBold, out simulateItalic);
                return new FontResolverInfo(face, simulateBold, simulateItalic);
            }
        }

        /// <summary>
        /// Gets the bytes of a physical font with specified face name
        /// </summary>
        public byte[] GetFont(string faceName)
        {
            lock (sync)
            {
                byte[] retVal;
                if (fontData.TryGetValue(faceName, out retVal))
                {
                    return retVal;
                }

                string path;
                if (!facePaths.TryGetValue(faceName, out path))
                {
                    LogEnvironment.LogEvent($"Font face '{faceName}' is unknown to the font resolver.", LogSeverity.Error);
                    return null;
                }

                retVal = File.ReadAllBytes(path);
                fontData[faceName] = retVal;
                return retVal;
            }
        }

        /// <summary>
        /// Reads the family-name and the style information from a TrueType/OpenType file (name- and head-table)
        /// </summary>
        private static bool TryReadFontInfo(string fileName, out string familyName, out bool bold, out bool italic)
        {
            familyName = null;
            bold = false;
            italic = false;
            using (var reader = new BinaryReader(File.OpenRead(fileName)))
            {
                uint version = ReadUInt32(reader);
                if (version != 0x00010000 && version != 0x4F54544F /*OTTO*/ && version != 0x74727565 /*true*/)
                {
                    return false;
                }

                int numTables = ReadUInt16(reader);
                reader.BaseStream.Seek(6, SeekOrigin.Current);
                long nameOffset = -1, headOffset = -1;
                for (int i = 0; i < numTables; i++)
                {
                    var tag = Encoding.ASCII.GetString(reader.ReadBytes(4));
                    ReadUInt32(reader); // checksum
                    long offset = ReadUInt32(reader);
                    ReadUInt32(reader); // length
                    if (tag == "name")
                    {
                        nameOffset = offset;
                    }
                    else if (tag == "head")
                    {
                        headOffset = offset;
                    }
                }

                if (nameOffset < 0)
                {
                    return false;
                }

                if (headOffset >= 0)
                {
                    reader.BaseStream.Seek(headOffset + 44, SeekOrigin.Begin);
                    int macStyle = ReadUInt16(reader);
                    bold = (macStyle & 1) != 0;
                    italic = (macStyle & 2) != 0;
                }

                reader.BaseStream.Seek(nameOffset, SeekOrigin.Begin);
                ReadUInt16(reader); // format
                int count = ReadUInt16(reader);
                int stringOffset = ReadUInt16(reader);
                string windowsEnglish = null, windowsAny = null, mac = null;
                for (int i = 0; i < count; i++)
                {
                    int platformId = ReadUInt16(reader);
                    int encodingId = ReadUInt16(reader);
                    int languageId = ReadUInt16(reader);
                    int nameId = ReadUInt16(reader);
                    int length = ReadUInt16(reader);
                    int offset = ReadUInt16(reader);
                    if (nameId != 1)
                    {
                        continue;
                    }

                    long position = reader.BaseStream.Position;
                    reader.BaseStream.Seek(nameOffset + stringOffset + offset, SeekOrigin.Begin);
                    var raw = reader.ReadBytes(length);
                    reader.BaseStream.Seek(position, SeekOrigin.Begin);
                    if (platformId == 3 && (encodingId == 0 || encodingId == 1))
                    {
                        var value = Encoding.BigEndianUnicode.GetString(raw);
                        if (languageId == 0x409)
                        {
                            windowsEnglish = value;
                        }
                        else if (windowsAny == null)
                        {
                            windowsAny = value;
                        }
                    }
                    else if (platformId == 1 && encodingId == 0 && mac == null)
                    {
                        mac = Encoding.ASCII.GetString(raw);
                    }
                }

                familyName = (windowsEnglish ?? windowsAny ?? mac)?.Trim();
                return !string.IsNullOrEmpty(familyName);
            }
        }

        private static int ReadUInt16(BinaryReader reader)
        {
            var b = reader.ReadBytes(2);
            if (b.Length != 2)
            {
                throw new EndOfStreamException();
            }

            return (b[0] << 8) | b[1];
        }

        private static uint ReadUInt32(BinaryReader reader)
        {
            var b = reader.ReadBytes(4);
            if (b.Length != 4)
            {
                throw new EndOfStreamException();
            }

            return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        }

        private class FontFamilyFiles
        {
            private readonly string[] faces = new string[4];

            public FontFamilyFiles(string familyName)
            {
                FamilyName = familyName;
            }

            public string FamilyName { get; }

            public string SetFace(bool bold, bool italic, string fileName)
            {
                int index = (bold ? 1 : 0) | (italic ? 2 : 0);
                if (faces[index] != null)
                {
                    // the first file wins (e.g. machine-wide fonts before additional directories with the same face)
                    return null;
                }

                faces[index] = $"{FamilyName}#{index}";
                return faces[index];
            }

            public string GetBestFace(bool bold, bool italic, out bool simulateBold, out bool simulateItalic)
            {
                int wanted = (bold ? 1 : 0) | (italic ? 2 : 0);
                int[] candidates;
                switch (wanted)
                {
                    case 3:
                        candidates = new[] { 3, 1, 2, 0 };
                        break;
                    case 2:
                        candidates = new[] { 2, 0, 3, 1 };
                        break;
                    case 1:
                        candidates = new[] { 1, 0, 3, 2 };
                        break;
                    default:
                        candidates = new[] { 0, 1, 2, 3 };
                        break;
                }

                var found = candidates.First(n => faces[n] != null);
                simulateBold = bold && (found & 1) == 0;
                simulateItalic = italic && (found & 2) == 0;
                return faces[found];
            }
        }
    }
}
