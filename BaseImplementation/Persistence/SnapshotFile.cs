#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using MemoryPack;
using UnityEngine;

namespace UnityGameFrameworkImplementations.BaseImplementation.Persistence
{
    /// <summary>
    /// Transforms a deserialized <see cref="WorldSnapshot"/> from <see cref="FromVersion"/> to <c>FromVersion + 1</c>.
    /// </summary>
    public interface ISnapshotMigration
    {
        ushort FromVersion { get; }
        void Migrate(WorldSnapshot snapshot);
    }

    /// <summary>
    /// Binary file container for <see cref="WorldSnapshot"/> with raw header, optional Deflate compression,
    /// atomic disk writes, and sequential version migrations.
    ///
    /// <para><b>Binary Layout:</b>
    /// <c>[4B magic "SOSV"][2B ushort FormatVersion][1B flags (bit0 = Deflate)][payload]</c></para>
    /// </summary>
    public static class SnapshotFile
    {
        public const ushort CurrentFormatVersion = 1;
        private const byte FlagDeflate = 1 << 0;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("SOSV");

        private static readonly List<ISnapshotMigration> Migrations = new List<ISnapshotMigration>();

        /// <summary>
        /// Registers a snapshot migration step. Duplicates for the same <see cref="ISnapshotMigration.FromVersion"/> are ignored.
        /// </summary>
        public static void RegisterMigration(ISnapshotMigration migration)
        {
            if (migration == null) throw new ArgumentNullException(nameof(migration));
            for (int i = 0; i < Migrations.Count; i++)
            {
                if (Migrations[i].FromVersion == migration.FromVersion) return;
            }
            Migrations.Add(migration);
            Migrations.Sort((a, b) => a.FromVersion.CompareTo(b.FromVersion));
        }

        public static string GetSavesDirectory()
        {
            return Path.Combine(Application.persistentDataPath, "Saves");
        }

        public static string GetSlotPath(string slotName)
        {
            string safeName = SanitizeSlotName(slotName);
            return Path.Combine(GetSavesDirectory(), safeName + ".sav");
        }

        /// <summary>
        /// Serializes <paramref name="snapshot"/> into the versioned binary container format.
        /// </summary>
        public static byte[] Encode(WorldSnapshot snapshot, bool compress = true)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));

            byte[] rawPayload = MemoryPackSerializer.Serialize(snapshot);
            byte flags = 0;
            byte[] payloadToWrite = rawPayload;

            if (compress)
            {
                flags |= FlagDeflate;
                using (var compressedStream = new MemoryStream())
                {
                    using (var deflate = new DeflateStream(compressedStream, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
                    {
                        deflate.Write(rawPayload, 0, rawPayload.Length);
                    }
                    payloadToWrite = compressedStream.ToArray();
                }
            }

            using (var ms = new MemoryStream(Magic.Length + sizeof(ushort) + sizeof(byte) + payloadToWrite.Length))
            using (var writer = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(Magic);
                writer.Write(CurrentFormatVersion);
                writer.Write(flags);
                writer.Write(payloadToWrite);
                writer.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Decodes a binary snapshot container, verifies magic/version, decompresses if flagged,
        /// deserializes with MemoryPack, and runs registered <see cref="ISnapshotMigration"/> steps.
        /// </summary>
        public static WorldSnapshot Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < Magic.Length + sizeof(ushort) + sizeof(byte))
            {
                throw new InvalidDataException("Snapshot buffer is null or too short.");
            }

            using (var ms = new MemoryStream(bytes, writable: false))
            using (var reader = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true))
            {
                byte[] magic = reader.ReadBytes(Magic.Length);
                for (int i = 0; i < Magic.Length; i++)
                {
                    if (magic[i] != Magic[i])
                    {
                        throw new InvalidDataException("Invalid snapshot file magic header.");
                    }
                }

                ushort formatVersion = reader.ReadUInt16();
                if (formatVersion > CurrentFormatVersion)
                {
                    throw new InvalidDataException($"Snapshot format version {formatVersion} is newer than supported version {CurrentFormatVersion}.");
                }

                byte flags = reader.ReadByte();
                int remaining = (int)(ms.Length - ms.Position);
                byte[] payload = reader.ReadBytes(remaining);

                if ((flags & FlagDeflate) != 0)
                {
                    using (var compressedMs = new MemoryStream(payload, writable: false))
                    using (var deflate = new DeflateStream(compressedMs, CompressionMode.Decompress))
                    using (var outputMs = new MemoryStream())
                    {
                        deflate.CopyTo(outputMs);
                        payload = outputMs.ToArray();
                    }
                }

                WorldSnapshot? snapshot = MemoryPackSerializer.Deserialize<WorldSnapshot>(payload);
                if (snapshot == null)
                {
                    throw new InvalidDataException("Failed to deserialize WorldSnapshot payload.");
                }

                ApplyMigrations(snapshot, formatVersion);
                return snapshot;
            }
        }

        /// <summary>
        /// Atomically writes <paramref name="encodedBytes"/> to <paramref name="slotName"/> on a background thread
        /// (<c>.tmp</c> -> <c>.sav</c> with <c>.bak</c> backup).
        /// </summary>
        public static Task WriteSlotAsync(string slotName, byte[] encodedBytes)
        {
            string targetPath = GetSlotPath(slotName);
            string directory = Path.GetDirectoryName(targetPath)!;
            string tmpPath = targetPath + ".tmp";
            string bakPath = targetPath + ".bak";

            return Task.Run(() =>
            {
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(tmpPath, encodedBytes);

                if (File.Exists(targetPath))
                {
                    File.Replace(tmpPath, targetPath, bakPath, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tmpPath, targetPath);
                }
            });
        }

        public static bool TryReadSlot(string slotName, out byte[] bytes)
        {
            string path = GetSlotPath(slotName);
            if (!File.Exists(path))
            {
                bytes = Array.Empty<byte>();
                return false;
            }

            bytes = File.ReadAllBytes(path);
            return true;
        }

        private static void ApplyMigrations(WorldSnapshot snapshot, ushort fromVersion)
        {
            ushort version = fromVersion;
            while (version < CurrentFormatVersion)
            {
                ISnapshotMigration? step = null;
                for (int i = 0; i < Migrations.Count; i++)
                {
                    if (Migrations[i].FromVersion == version)
                    {
                        step = Migrations[i];
                        break;
                    }
                }

                step?.Migrate(snapshot);
                version++;
            }
        }

        private static string SanitizeSlotName(string slotName)
        {
            if (string.IsNullOrWhiteSpace(slotName)) return "autosave";
            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(slotName.Length);
            for (int i = 0; i < slotName.Length; i++)
            {
                char c = slotName[i];
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            return sb.ToString();
        }
    }
}
