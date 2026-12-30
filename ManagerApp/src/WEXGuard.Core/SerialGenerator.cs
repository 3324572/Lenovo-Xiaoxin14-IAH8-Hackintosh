using System.Security.Cryptography;

namespace WEXGuard.Core;

public static class SerialGenerator
{
    private const string AlphaNum = "ABCDEFGHJKLMNPQRSTUVWXYZ0123456789"; // excludes I and O to reduce confusion
    private const string HexUpper = "0123456789ABCDEF";

    private static string RandomChars(string alphabet, int count)
    {
        var buf = new byte[count];
        RandomNumberGenerator.Fill(buf);
        return new string(buf.Select(b => alphabet[b % alphabet.Length]).ToArray());
    }

    public static SerialSet GenerateMacBookPro16_2()
    {
        // Locally generated only, never transmitted anywhere.
        string mlb = "C02" + RandomChars(AlphaNum, 14);      // 17 chars
        string serial = "C02" + RandomChars(AlphaNum, 9);     // 12 chars
        byte[] uuidBytes = RandomNumberGenerator.GetBytes(16);
        uuidBytes[6] = (byte)((uuidBytes[6] & 0x0F) | 0x40); // version 4
        uuidBytes[8] = (byte)((uuidBytes[8] & 0x3F) | 0x80); // variant
        string uuid = Guid.NewGuid().ToString().ToUpperInvariant();
        byte[] rom = RandomNumberGenerator.GetBytes(6);
        rom[0] = (byte)((rom[0] & 0xFE) | 0x02); // unicast + locally administered
        return new SerialSet { MLB = mlb, Serial = serial, UUID = uuid, ROM = rom };
    }
}
