using System.Security.Cryptography;
using System.Text;

namespace MemeApp.Demo.Contracts;

public static class EntryHash
{
    public static string Compute(string entry)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entry)));
}
