using System.Globalization;
using System.Security.Cryptography;

namespace MemeApp.Users.Core;

internal sealed class RandomConfirmationCodeGenerator : IConfirmationCodeGenerator
{
    public ConfirmationCode Generate() =>
        ConfirmationCode.New(RandomNumberGenerator.GetInt32(10_000).ToString("D4", CultureInfo.InvariantCulture));
}
