using System.Reflection;
using System.Runtime.CompilerServices;

var assembly = Assembly.Load("MemeApp.PrivateMetadata.Contracts");
string[] expectedTypes =
[
    "PrivateMetadataEntry",
    "PrivateMetadataErrorCategory",
    "PrivateMetadataFailure",
    "PrivateMetadataRequest",
    "PrivateMetadataRequestDecoder",
    "PrivateMetadataResponse",
    "PrivateMetadataSuccess",
];

foreach (string name in expectedTypes)
{
    var type = assembly.GetType($"MemeApp.PrivateMetadata.Contracts.{name}", throwOnError: true)!;
    if (!type.IsNotPublic || type.Assembly != assembly)
    {
        throw new InvalidOperationException($"{name} must remain internal in the referenced contract assembly.");
    }
}

if (assembly.GetExportedTypes().Length != 0
    || assembly.GetCustomAttributes<InternalsVisibleToAttribute>().Any())
{
    throw new InvalidOperationException("The contract assembly must not expose types or grant friend assembly access.");
}

Console.WriteLine("Contract assembly boundary checks passed.");
