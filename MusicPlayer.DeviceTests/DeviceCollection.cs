namespace MusicPlayer.DeviceTests;

/// <summary>
/// Todas las pruebas del dispositivo en una sola coleccion: comparten la biblioteca, el servicio de
/// medios y la actividad, asi que van una detras de otra.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DeviceCollection
{
    public const string Name = "Dispositivo";
}

/// <summary>Las pruebas de una clase se ejecutan por orden de nombre (T01, T02...).</summary>
public sealed class ByNameOrderer : Xunit.Sdk.ITestCaseOrderer
{
    public IEnumerable<TTestCase> OrderTestCases<TTestCase>(IEnumerable<TTestCase> testCases)
        where TTestCase : Xunit.Abstractions.ITestCase =>
        testCases.OrderBy(t => t.TestMethod.Method.Name, StringComparer.Ordinal);
}
