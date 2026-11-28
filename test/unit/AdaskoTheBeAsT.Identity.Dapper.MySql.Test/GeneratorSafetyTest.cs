using AdaskoTheBeAsT.Identity.Dapper.Abstractions;
using AdaskoTheBeAsT.Identity.Dapper.Testing;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Xunit;
#if MYSQL_CONNECTOR
using MySqlGenerator = Atb.MySqlConnector.SrcGen;
#else
using MySqlGenerator = Atb.MySql.SrcGen;
#endif

namespace AdaskoTheBeAsT.Identity.Dapper.MySql.Test;

public sealed class GeneratorSafetyTest : GeneratorSafetyTestBase
{
    [Theory]
    [InlineData("Guid", false, "SET @NewId=UUID();")]
    [InlineData("System.Guid", true, "SELECT @Id AS Id;")]
    [InlineData("int", false, "LAST_INSERT_ID()")]
    [InlineData("Int32", false, "LAST_INSERT_ID()")]
    [InlineData("System.Int32", false, "LAST_INSERT_ID()")]
    [InlineData("uint", false, "LAST_INSERT_ID()")]
    [InlineData("UInt32", false, "LAST_INSERT_ID()")]
    [InlineData("System.UInt32", false, "LAST_INSERT_ID()")]
    [InlineData("long", false, "LAST_INSERT_ID()")]
    [InlineData("Int64", false, "LAST_INSERT_ID()")]
    [InlineData("System.Int64", false, "LAST_INSERT_ID()")]
    [InlineData("ulong", false, "LAST_INSERT_ID()")]
    [InlineData("UInt64", false, "LAST_INSERT_ID()")]
    [InlineData("USystem.Int64", false, "LAST_INSERT_ID()")]
    [InlineData("string", false, "SET @NewId=UUID();")]
    [InlineData("String", true, "SELECT @Id AS Id;")]
    [InlineData("System.String", false, "SET @NewId=UUID();")]
    public void MySqlIdentityHelperGetInsertTemplateReturnsExpectedSql(string keyTypeName, bool insertOwnId, string expectedFragment)
    {
        var helper = new MySqlIdentityHelper();

        helper.GuidNameSet.Should().Contain("Guid");
        helper.NumberNameSet.Should().Contain("int");
        helper.StringNameSet.Should().Contain("string");

        var template = helper.GetInsertTemplate("AspNetUsers", keyTypeName, insertOwnId);

        template.Should().Contain(expectedFragment);
    }

    [Fact]
    public void MySqlIdentityHelperGetInsertTemplateThrowsForUnknownKeyType()
    {
        var helper = new MySqlIdentityHelper();

        var act = () => helper.GetInsertTemplate("AspNetUsers", "short", insertOwnId: false);

        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("keyTypeName");
    }

    [Theory]
    [InlineData("ApplicationUserOnlyStore")]
    [InlineData("ApplicationUserStore")]
    [InlineData("ApplicationRoleStore")]
    public void GeneratedStoreUsesTheSelectedDriver(string storeName)
    {
        var (_, compilation) = GeneratorCompilation.Run(Model("Guid", ownId: false), CreateGenerator());
        GeneratorCompilation.AssertCompiles(compilation);
#if MYSQL_CONNECTOR
        var connectionType = typeof(global::MySqlConnector.MySqlConnection);
#else
        var connectionType = typeof(global::MySql.Data.MySqlClient.MySqlConnection);
#endif
        var expectedConnection = compilation.GetTypeByMetadataName(connectionType.FullName!);
        expectedConnection.Should().NotBeNull();
        var providerDefinition = compilation.GetTypeByMetadataName(typeof(IIdentityDbConnectionProvider<>).FullName!)!;
        var store = compilation.GetTypeByMetadataName($"Consumer.{storeName}")!;
        var provider = store.InstanceConstructors.Should().ContainSingle().Which.Parameters.Should().ContainSingle().Which.Type;
        SymbolEqualityComparer.Default.Equals(providerDefinition.Construct(expectedConnection), provider).Should().BeTrue();
        SymbolEqualityComparer.Default.Equals(expectedConnection, store.BaseType!.TypeArguments.Last()).Should().BeTrue();
    }

    protected override IIncrementalGenerator CreateGenerator() => new MySqlGenerator();
}
