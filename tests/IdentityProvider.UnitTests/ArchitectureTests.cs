using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace IdentityProvider.UnitTests;

public class ArchitectureTests
{
    private static readonly Assembly Domain = Assembly.Load("IdentityProvider.Domain");

    [Fact]
    public void Domain_only_references_the_base_class_library()
    {
        var references = Domain.GetReferencedAssemblies();

        Assert.All(references, reference => Assert.StartsWith("System.", reference.Name));
    }

    [Fact]
    public void Domain_does_not_use_files_or_the_network()
    {
        Assert.Empty(FileAndNetworkTypesUsedBy(Domain));
    }

    [Fact]
    public void File_and_network_types_are_found_when_used()
    {
        // This project uses both right here. Without this test, a check that finds nothing would also pass.
        var types = FileAndNetworkTypesUsedBy(typeof(ArchitectureTests).Assembly);

        Assert.Contains(typeof(File).FullName, types);
        Assert.Contains(typeof(HttpClient).FullName, types);
    }

    /// <summary>
    /// Reads the types named in the compiled code. Assembly names are not enough, because
    /// <see cref="File"/> lives in the same assembly as <see cref="string"/>.
    /// </summary>
    private static List<string> FileAndNetworkTypesUsedBy(Assembly assembly)
    {
        using var file = new PEReader(File.OpenRead(assembly.Location));
        var metadata = file.GetMetadataReader();

        return [.. metadata.TypeReferences
            .Select(metadata.GetTypeReference)
            .Select(type => $"{metadata.GetString(type.Namespace)}.{metadata.GetString(type.Name)}")
            .Where(name => name.StartsWith("System.IO.") || name.StartsWith("System.Net."))];
    }
}
