using System;
using System.Collections.Generic;
using System.Text;

namespace Survival;

/// <summary>
/// The packed save file format (Mark 2026-12-14: "eventually we'll be shipping this game to customers and typically save
/// files aren't in json so whatever compression we need to do we should do it now"). One file holds every part of a save
/// as a named section. Each section is compressed on its own (LZ4 block format, written here in plain C# because the
/// s&amp;box whitelist does not promise <c>System.IO.Compression</c>) and carries a CRC-32 of its unpacked bytes, so a file
/// cut short by a crash or damaged on disk is caught at load instead of loading half a world.
/// <para>Layout, all numbers little-endian:</para>
/// <code>
/// "2TSV"            4 bytes  magic
/// version           u16      FormatVersion
/// section count     u16
/// per section:      name length u8, name (UTF-8), codec u8 (0 stored, 1 LZ4 block),
///                   unpacked length u32, packed length u32, CRC-32 of the unpacked bytes u32
/// header CRC-32     u32      of every byte before it
/// section bytes     the packed bytes of each section, in table order
/// </code>
/// Nothing in here touches the engine, so the same file builds in a plain .NET test project.
/// </summary>
public static class SaveArchive
{
	public const byte CodecStored = 0;
	public const byte CodecLz4 = 1;

	/// <summary>Bump when the layout above changes; <see cref="TryUnpack"/> refuses a newer version than it knows.</summary>
	public const ushort FormatVersion = 1;

	static readonly byte[] Magic = { (byte)'2', (byte)'T', (byte)'S', (byte)'V' };

	/// <summary>Largest unpacked section this reader accepts (a damaged length must not allocate gigabytes).</summary>
	public const int MaxSectionBytes = 256 * 1024 * 1024;

	/// <summary>True when <paramref name="data"/> starts like a packed save (cheap check, no CRC).</summary>
	public static bool LooksLikeArchive( byte[] data )
		=> data is not null && data.Length >= 4 && data[0] == Magic[0] && data[1] == Magic[1] && data[2] == Magic[2] && data[3] == Magic[3];

	/// <summary>One file from <paramref name="sections"/> (name → unpacked bytes), in the order given. Names are 1 to 255 UTF-8 bytes and unique.</summary>
	public static byte[] Pack( IReadOnlyList<KeyValuePair<string, byte[]>> sections )
	{
		if ( sections is null )
			throw new ArgumentNullException( nameof( sections ) );
		if ( sections.Count > ushort.MaxValue )
			throw new ArgumentException( "too many sections" );

		var names = new byte[sections.Count][];
		var packed = new byte[sections.Count][];
		var codecs = new byte[sections.Count];
		var seen = new HashSet<string>( StringComparer.Ordinal );
		var headerLength = 4 + 2 + 2 + 4;
		var bodyLength = 0L;

		for ( var i = 0; i < sections.Count; i++ )
		{
			var name = sections[i].Key ?? "";
			var raw = sections[i].Value ?? Array.Empty<byte>();
			var nameBytes = Encoding.UTF8.GetBytes( name );
			if ( nameBytes.Length == 0 || nameBytes.Length > 255 )
				throw new ArgumentException( $"section name '{name}' must be 1 to 255 bytes" );
			if ( !seen.Add( name ) )
				throw new ArgumentException( $"section '{name}' appears twice" );
			if ( raw.Length > MaxSectionBytes )
				throw new ArgumentException( $"section '{name}' is larger than {MaxSectionBytes} bytes" );

			var lz = Lz4Compress( raw );
			var useLz = lz.Length < raw.Length;
			names[i] = nameBytes;
			packed[i] = useLz ? lz : raw;
			codecs[i] = useLz ? CodecLz4 : CodecStored;
			headerLength += 1 + nameBytes.Length + 1 + 4 + 4 + 4;
			bodyLength += packed[i].Length;
		}

		var output = new byte[headerLength + bodyLength];
		var at = 0;
		for ( var i = 0; i < 4; i++ )
			output[at++] = Magic[i];
		WriteU16( output, ref at, FormatVersion );
		WriteU16( output, ref at, (ushort)sections.Count );
		for ( var i = 0; i < sections.Count; i++ )
		{
			var raw = sections[i].Value ?? Array.Empty<byte>();
			output[at++] = (byte)names[i].Length;
			Buffer.BlockCopy( names[i], 0, output, at, names[i].Length );
			at += names[i].Length;
			output[at++] = codecs[i];
			WriteU32( output, ref at, (uint)raw.Length );
			WriteU32( output, ref at, (uint)packed[i].Length );
			WriteU32( output, ref at, Crc32( raw, 0, raw.Length ) );
		}
		WriteU32( output, ref at, Crc32( output, 0, at ) );
		for ( var i = 0; i < sections.Count; i++ )
		{
			Buffer.BlockCopy( packed[i], 0, output, at, packed[i].Length );
			at += packed[i].Length;
		}
		return output;
	}

	/// <summary>
	/// Every section of a packed file (name → unpacked bytes), or false with <paramref name="error"/> saying what is wrong:
	/// not a save, a newer format, cut short, or a checksum that does not match.
	/// </summary>
	public static bool TryUnpack( byte[] data, out Dictionary<string, byte[]> sections, out string error )
	{
		sections = null;
		error = null;
		if ( !LooksLikeArchive( data ) )
		{
			error = "not a packed save (wrong magic)";
			return false;
		}

		var at = 4;
		if ( !TryReadU16( data, ref at, out var version ) || !TryReadU16( data, ref at, out var count ) )
		{
			error = "cut short in the header";
			return false;
		}
		if ( version == 0 || version > FormatVersion )
		{
			error = $"format version {version} is newer than this build reads ({FormatVersion})";
			return false;
		}

		var entryNames = new string[count];
		var entryCodecs = new byte[count];
		var entryRaw = new uint[count];
		var entryPacked = new uint[count];
		var entryCrc = new uint[count];
		for ( var i = 0; i < count; i++ )
		{
			if ( at >= data.Length )
			{
				error = "cut short in the section table";
				return false;
			}
			int nameLength = data[at++];
			if ( nameLength == 0 || at + nameLength + 1 + 12 > data.Length )
			{
				error = "cut short in the section table";
				return false;
			}
			entryNames[i] = Encoding.UTF8.GetString( data, at, nameLength );
			at += nameLength;
			entryCodecs[i] = data[at++];
			TryReadU32( data, ref at, out entryRaw[i] );
			TryReadU32( data, ref at, out entryPacked[i] );
			TryReadU32( data, ref at, out entryCrc[i] );
		}

		var headerEnd = at;
		if ( !TryReadU32( data, ref at, out var headerCrc ) )
		{
			error = "cut short before the header checksum";
			return false;
		}
		if ( Crc32( data, 0, headerEnd ) != headerCrc )
		{
			error = "header checksum does not match (the file is damaged)";
			return false;
		}

		var result = new Dictionary<string, byte[]>( StringComparer.Ordinal );
		for ( var i = 0; i < count; i++ )
		{
			var name = entryNames[i];
			if ( entryRaw[i] > MaxSectionBytes || entryPacked[i] > MaxSectionBytes )
			{
				error = $"section '{name}' claims an impossible size";
				return false;
			}
			var packedLength = (int)entryPacked[i];
			var rawLength = (int)entryRaw[i];
			if ( (long)at + packedLength > data.Length )
			{
				error = $"cut short in section '{name}'";
				return false;
			}

			byte[] raw;
			switch ( entryCodecs[i] )
			{
				case CodecStored:
					if ( packedLength != rawLength )
					{
						error = $"section '{name}' has mismatched lengths";
						return false;
					}
					raw = new byte[rawLength];
					Buffer.BlockCopy( data, at, raw, 0, rawLength );
					break;
				case CodecLz4:
					if ( !TryLz4Decompress( data, at, packedLength, rawLength, out raw ) )
					{
						error = $"section '{name}' does not decompress (the file is damaged)";
						return false;
					}
					break;
				default:
					error = $"section '{name}' uses unknown codec {entryCodecs[i]}";
					return false;
			}

			if ( Crc32( raw, 0, raw.Length ) != entryCrc[i] )
			{
				error = $"section '{name}' checksum does not match (the file is damaged)";
				return false;
			}
			if ( !result.TryAdd( name, raw ) )
			{
				error = $"section '{name}' appears twice";
				return false;
			}
			at += packedLength;
		}

		if ( at != data.Length )
		{
			error = $"{data.Length - at} unexpected bytes after the last section";
			return false;
		}

		sections = result;
		return true;
	}

	// ---- CRC-32 (IEEE 802.3, the zip / PNG one) ----

	static uint[] _crcTable;

	public static uint Crc32( byte[] data, int offset, int count )
	{
		var table = _crcTable ??= BuildCrcTable();
		var crc = 0xFFFFFFFFu;
		var end = offset + count;
		for ( var i = offset; i < end; i++ )
			crc = table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
		return ~crc;
	}

	static uint[] BuildCrcTable()
	{
		var table = new uint[256];
		for ( uint n = 0; n < 256; n++ )
		{
			var c = n;
			for ( var k = 0; k < 8; k++ )
				c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
			table[n] = c;
		}
		return table;
	}

	// ---- LZ4 block format (https://github.com/lz4/lz4/blob/dev/doc/lz4_Block_format.md) ----

	const int MinMatch = 4;
	const int LastLiterals = 5;
	const int MatchFindLimit = 12;
	const int MaxOffset = 65535;
	const int HashBits = 16;

	/// <summary>LZ4 block of <paramref name="src"/> (greedy, one hash probe: fast, about 4x to 10x on save JSON).</summary>
	public static byte[] Lz4Compress( byte[] src )
	{
		var n = src.Length;
		var dst = new byte[n + n / 255 + 16];
		var op = 0;
		var anchor = 0;

		if ( n >= MatchFindLimit + 1 )
		{
			var table = new int[1 << HashBits];
			var matchLimit = n - LastLiterals;
			var lastMatchStart = n - MatchFindLimit;
			var ip = 0;
			while ( ip <= lastMatchStart )
			{
				var sequence = Read32( src, ip );
				var hash = (int)((sequence * 2654435761u) >> (32 - HashBits));
				var candidate = table[hash] - 1;
				table[hash] = ip + 1;

				if ( candidate < 0 || ip - candidate > MaxOffset || Read32( src, candidate ) != sequence )
				{
					ip++;
					continue;
				}

				var length = MinMatch;
				while ( ip + length < matchLimit && src[candidate + length] == src[ip + length] )
					length++;

				WriteSequence( src, anchor, ip - anchor, ip - candidate, length, dst, ref op );
				ip += length;
				anchor = ip;
			}
		}

		WriteLastLiterals( src, anchor, n - anchor, dst, ref op );
		var result = new byte[op];
		Buffer.BlockCopy( dst, 0, result, 0, op );
		return result;
	}

	static void WriteSequence( byte[] src, int literalStart, int literalLength, int offset, int matchLength, byte[] dst, ref int op )
	{
		var matchCode = matchLength - MinMatch;
		dst[op++] = (byte)((Math.Min( literalLength, 15 ) << 4) | Math.Min( matchCode, 15 ));
		if ( literalLength >= 15 )
			WriteLengthTail( literalLength - 15, dst, ref op );
		Buffer.BlockCopy( src, literalStart, dst, op, literalLength );
		op += literalLength;
		dst[op++] = (byte)(offset & 0xFF);
		dst[op++] = (byte)(offset >> 8);
		if ( matchCode >= 15 )
			WriteLengthTail( matchCode - 15, dst, ref op );
	}

	static void WriteLastLiterals( byte[] src, int literalStart, int literalLength, byte[] dst, ref int op )
	{
		dst[op++] = (byte)(Math.Min( literalLength, 15 ) << 4);
		if ( literalLength >= 15 )
			WriteLengthTail( literalLength - 15, dst, ref op );
		Buffer.BlockCopy( src, literalStart, dst, op, literalLength );
		op += literalLength;
	}

	static void WriteLengthTail( int rest, byte[] dst, ref int op )
	{
		while ( rest >= 255 )
		{
			dst[op++] = 255;
			rest -= 255;
		}
		dst[op++] = (byte)rest;
	}

	/// <summary>Unpacks an LZ4 block of exactly <paramref name="rawLength"/> bytes; false on any malformed input (never throws on bad data).</summary>
	public static bool TryLz4Decompress( byte[] src, int offset, int count, int rawLength, out byte[] raw )
	{
		raw = null;
		if ( rawLength < 0 || offset < 0 || count < 0 || (long)offset + count > src.Length )
			return false;

		var dst = new byte[rawLength];
		var ip = offset;
		var end = offset + count;
		var op = 0;
		while ( true )
		{
			if ( ip >= end )
				return false;
			int token = src[ip++];

			var literalLength = token >> 4;
			if ( literalLength == 15 && !TryReadLengthTail( src, ref ip, end, ref literalLength ) )
				return false;
			if ( literalLength > end - ip || literalLength > rawLength - op )
				return false;
			Buffer.BlockCopy( src, ip, dst, op, literalLength );
			ip += literalLength;
			op += literalLength;

			if ( ip == end )
				break;

			if ( end - ip < 2 )
				return false;
			var matchOffset = src[ip] | (src[ip + 1] << 8);
			ip += 2;
			if ( matchOffset == 0 || matchOffset > op )
				return false;

			var matchLength = token & 15;
			if ( matchLength == 15 && !TryReadLengthTail( src, ref ip, end, ref matchLength ) )
				return false;
			matchLength += MinMatch;
			if ( matchLength > rawLength - op )
				return false;

			var from = op - matchOffset;
			for ( var k = 0; k < matchLength; k++ )
				dst[op + k] = dst[from + k];
			op += matchLength;
		}

		if ( op != rawLength )
			return false;
		raw = dst;
		return true;
	}

	static bool TryReadLengthTail( byte[] src, ref int ip, int end, ref int length )
	{
		int b;
		do
		{
			if ( ip >= end )
				return false;
			b = src[ip++];
			length += b;
			if ( length > MaxSectionBytes )
				return false;
		}
		while ( b == 255 );
		return true;
	}

	// ---- little-endian helpers ----

	static uint Read32( byte[] b, int i )
		=> (uint)(b[i] | (b[i + 1] << 8) | (b[i + 2] << 16) | (b[i + 3] << 24));

	static void WriteU16( byte[] b, ref int at, ushort v )
	{
		b[at++] = (byte)v;
		b[at++] = (byte)(v >> 8);
	}

	static void WriteU32( byte[] b, ref int at, uint v )
	{
		b[at++] = (byte)v;
		b[at++] = (byte)(v >> 8);
		b[at++] = (byte)(v >> 16);
		b[at++] = (byte)(v >> 24);
	}

	static bool TryReadU16( byte[] b, ref int at, out ushort v )
	{
		v = 0;
		if ( at + 2 > b.Length )
			return false;
		v = (ushort)(b[at] | (b[at + 1] << 8));
		at += 2;
		return true;
	}

	static bool TryReadU32( byte[] b, ref int at, out uint v )
	{
		v = 0;
		if ( at + 4 > b.Length )
			return false;
		v = Read32( b, at );
		at += 4;
		return true;
	}
}
