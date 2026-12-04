using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PlayniteSteamShortcut.Services
{
    /// <summary>
    /// Minimal reader/writer for Valve's binary KeyValues format (shortcuts.vdf).
    /// Values are kept as string, int, long, float, ulong or VdfDictionary, and their
    /// order is preserved so that a load/save cycle is byte identical.
    /// </summary>
    public sealed class VdfDocument
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public VdfDocument(string rootName, VdfDictionary root)
            : this(rootName, root, new byte[0])
        {
        }

        private VdfDocument(string rootName, VdfDictionary root, byte[] trailingBytes)
        {
            RootName = rootName ?? throw new ArgumentNullException(nameof(rootName));
            Root = root ?? throw new ArgumentNullException(nameof(root));
            this.trailingBytes = trailingBytes ?? new byte[0];
        }

        public string RootName { get; }
        public VdfDictionary Root { get; }

        // Steam appends extra 0x08 terminators after the root dictionary.
        private readonly byte[] trailingBytes;

        public static VdfDocument Load(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                return Read(stream);
            }
        }

        public static VdfDocument Read(Stream stream)
        {
            var type = stream.ReadByte();
            if (type != 0x00)
            {
                throw new InvalidDataException(
                    "Invalid VDF file: expected a root dictionary (type 0x00), found " +
                    (type < 0 ? "end of file" : "0x" + type.ToString("X2", CultureInfo.InvariantCulture)) + ".");
            }

            var name = ReadCString(stream);
            var root = ReadDictionaryBody(stream);

            var trailing = new List<byte>();
            int extra;
            while ((extra = stream.ReadByte()) >= 0)
            {
                if (extra != 0x08)
                {
                    throw new InvalidDataException("Invalid VDF file: unexpected data after the root.");
                }

                trailing.Add((byte)extra);
            }

            return new VdfDocument(name, root, trailing.ToArray());
        }

        public byte[] ToArray()
        {
            using (var stream = new MemoryStream())
            {
                Write(stream);
                return stream.ToArray();
            }
        }

        public void Write(Stream stream)
        {
            stream.WriteByte(0x00);
            WriteCString(stream, RootName);
            // WriteDictionaryBody ends with the dictionary terminator (0x08).
            WriteDictionaryBody(stream, Root);
            if (trailingBytes.Length > 0)
            {
                stream.Write(trailingBytes, 0, trailingBytes.Length);
            }
        }

        private static VdfDictionary ReadDictionaryBody(Stream stream)
        {
            var dictionary = new VdfDictionary();

            while (true)
            {
                var type = stream.ReadByte();
                if (type < 0)
                {
                    throw new EndOfStreamException("Truncated VDF file: missing dictionary terminator.");
                }

                if (type == 0x08)
                {
                    return dictionary;
                }

                var key = ReadCString(stream);
                switch (type)
                {
                    case 0x00:
                        dictionary.Add(key, ReadDictionaryBody(stream));
                        break;
                    case 0x01:
                        dictionary.Add(key, ReadCString(stream));
                        break;
                    case 0x02:
                        dictionary.Add(key, ReadInt32(stream));
                        break;
                    case 0x03:
                        dictionary.Add(key, ReadSingle(stream));
                        break;
                    case 0x07:
                        dictionary.Add(key, ReadUInt64(stream));
                        break;
                    case 0x0A:
                        dictionary.Add(key, ReadInt64(stream));
                        break;
                    default:
                        throw new InvalidDataException(
                            "Unsupported VDF type 0x" + type.ToString("X2", CultureInfo.InvariantCulture) +
                            " (key \"" + key + "\"). The file was not modified.");
                }
            }
        }

        private static void WriteDictionaryBody(Stream stream, VdfDictionary dictionary)
        {
            foreach (var item in dictionary.Items)
            {
                WriteValue(stream, item.Key, item.Value);
            }

            stream.WriteByte(0x08);
        }

        private static void WriteValue(Stream stream, string key, object value)
        {
            if (value is string text)
            {
                stream.WriteByte(0x01);
                WriteCString(stream, key);
                WriteCString(stream, text);
                return;
            }

            if (value is int intValue)
            {
                stream.WriteByte(0x02);
                WriteCString(stream, key);
                stream.Write(BitConverter.GetBytes(intValue), 0, 4);
                return;
            }

            if (value is float floatValue)
            {
                stream.WriteByte(0x03);
                WriteCString(stream, key);
                stream.Write(BitConverter.GetBytes(floatValue), 0, 4);
                return;
            }

            if (value is ulong ulongValue)
            {
                stream.WriteByte(0x07);
                WriteCString(stream, key);
                stream.Write(BitConverter.GetBytes(ulongValue), 0, 8);
                return;
            }

            if (value is long longValue)
            {
                stream.WriteByte(0x0A);
                WriteCString(stream, key);
                stream.Write(BitConverter.GetBytes(longValue), 0, 8);
                return;
            }

            if (value is VdfDictionary dictionary)
            {
                stream.WriteByte(0x00);
                WriteCString(stream, key);
                WriteDictionaryBody(stream, dictionary);
                return;
            }

            throw new InvalidDataException(
                "Cannot write a VDF value of type " + (value?.GetType().Name ?? "null") +
                " for key \"" + key + "\".");
        }

        private static string ReadCString(Stream stream)
        {
            var buffer = new List<byte>(32);
            while (true)
            {
                var value = stream.ReadByte();
                if (value < 0)
                {
                    throw new EndOfStreamException("Truncated VDF file while reading a string.");
                }

                if (value == 0)
                {
                    return Utf8.GetString(buffer.ToArray());
                }

                buffer.Add((byte)value);
            }
        }

        private static void WriteCString(Stream stream, string value)
        {
            if (value.IndexOf('\0') >= 0)
            {
                throw new InvalidDataException("VDF strings cannot contain null characters.");
            }

            var bytes = Utf8.GetBytes(value);
            stream.Write(bytes, 0, bytes.Length);
            stream.WriteByte(0);
        }

        private static int ReadInt32(Stream stream)
        {
            var buffer = ReadExactly(stream, 4);
            return BitConverter.ToInt32(buffer, 0);
        }

        private static long ReadInt64(Stream stream)
        {
            var buffer = ReadExactly(stream, 8);
            return BitConverter.ToInt64(buffer, 0);
        }

        private static ulong ReadUInt64(Stream stream)
        {
            var buffer = ReadExactly(stream, 8);
            return BitConverter.ToUInt64(buffer, 0);
        }

        private static float ReadSingle(Stream stream)
        {
            var buffer = ReadExactly(stream, 4);
            return BitConverter.ToSingle(buffer, 0);
        }

        private static byte[] ReadExactly(Stream stream, int count)
        {
            var buffer = new byte[count];
            var offset = 0;
            while (offset < count)
            {
                var read = stream.Read(buffer, offset, count - offset);
                if (read <= 0)
                {
                    throw new EndOfStreamException("Truncated VDF file.");
                }

                offset += read;
            }

            return buffer;
        }
    }

    public sealed class VdfDictionary
    {
        private readonly List<KeyValuePair<string, object>> items = new List<KeyValuePair<string, object>>();

        public IReadOnlyList<KeyValuePair<string, object>> Items => items;
        public int Count => items.Count;

        public bool ContainsKey(string key)
        {
            foreach (var item in items)
            {
                if (string.Equals(item.Key, key, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public object Get(string key)
        {
            foreach (var item in items)
            {
                if (string.Equals(item.Key, key, StringComparison.Ordinal))
                {
                    return item.Value;
                }
            }

            return null;
        }

        public string GetString(string key, string fallback = "")
        {
            return Get(key) as string ?? fallback;
        }

        public int GetInt(string key, int fallback = 0)
        {
            var value = Get(key);
            if (value is int intValue)
            {
                return intValue;
            }

            if (value is long longValue)
            {
                return unchecked((int)longValue);
            }

            return fallback;
        }

        public VdfDictionary GetDictionary(string key)
        {
            return Get(key) as VdfDictionary;
        }

        /// <summary>Replaces the value in place (same position) or appends the key.</summary>
        public void Set(string key, object value)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
                {
                    items[i] = new KeyValuePair<string, object>(key, value);
                    return;
                }
            }

            items.Add(new KeyValuePair<string, object>(key, value));
        }

        public void Add(string key, object value)
        {
            if (ContainsKey(key))
            {
                throw new InvalidDataException("Duplicate VDF key: \"" + key + "\".");
            }

            items.Add(new KeyValuePair<string, object>(key, value));
        }

        public bool Remove(string key)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (string.Equals(items[i].Key, key, StringComparison.Ordinal))
                {
                    items.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }
    }
}
