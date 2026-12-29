using System.Net.Http;
using Flurl.Http.Testing;
using Kavita.API.Database;
using Kavita.Database;
using Kavita.Database.Tests;
using Kavita.Models.DTOs.Hardcover;
using Kavita.Services.BookSync;
using Kavita.Services.Hardcover;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit.Abstractions;

namespace Kavita.Services.Tests.Hardcover;

public sealed class HardcoverServiceTests(ITestOutputHelper outputHelper) : AbstractDbTest(outputHelper), IDisposable
{
    private static readonly HardcoverKeyDto NoKey = new(false, HardcoverKeyStatus.Missing);

    private readonly HttpTest _httpTest = new();
    private IUnitOfWork _unitOfWork = null!;
    private DataContext _context = null!;

    public void Dispose() => _httpTest.Dispose();

    [Fact]
    public async Task HasNoKeyAtFirst()
    {
        await Setup();

        Assert.Equal(NoKey, await CreateService().GetKey());
        Assert.Equal(NoKey, await CreateService().CheckKey());
        _httpTest.ShouldNotHaveMadeACall();
    }

    [Fact]
    public async Task SavesAKeyHardcoverAccepts()
    {
        await Setup();
        RespondWithBooks();

        var updated = await CreateService().UpdateKey("good-key");

        Assert.Equal(new HardcoverKeyDto(true, HardcoverKeyStatus.Accepted), updated);
        Assert.Equal(new HardcoverKeyDto(true, HardcoverKeyStatus.Saved), await CreateService().GetKey());
        _httpTest.ShouldHaveCalled("https://api.hardcover.app/v1/graphql").WithVerb(HttpMethod.Post).Times(1);
    }

    [Theory]
    [InlineData("good-key")]
    [InlineData("  good-key\n")]
    [InlineData("Bearer good-key")]
    [InlineData("bearer good-\nkey")]
    public async Task UsesTheKey_HoweverItWasCopied(string copied)
    {
        await Setup();
        RespondWithBooks();
        await CreateService().UpdateKey(copied);

        await CreateService().CheckKey();

        _httpTest.ShouldHaveMadeACall().WithOAuthBearerToken("good-key").Times(2);
    }

    [Fact]
    public async Task DoesNotSaveAWrongKey()
    {
        await Setup();
        RespondWithWrongKey();

        Assert.Equal(new HardcoverKeyDto(false, HardcoverKeyStatus.Rejected), await CreateService().UpdateKey("wrong-key"));
        Assert.Equal(NoKey, await CreateService().GetKey());
    }

    [Fact]
    public async Task KeepsTheOldKey_WhenTheNewOneIsWrong()
    {
        await Setup();
        RespondWithBooks();
        await CreateService().UpdateKey("good-key");
        RespondWithWrongKey();

        Assert.Equal(new HardcoverKeyDto(true, HardcoverKeyStatus.Rejected), await CreateService().UpdateKey("wrong-key"));

        await CreateService().CheckKey();
        _httpTest.ShouldHaveMadeACall().WithOAuthBearerToken("good-key").Times(2);
    }

    [Theory]
    [InlineData("good–key")]
    [InlineData("good\0key")]
    public async Task RejectsWhatCanNotBeAKey(string apiKey)
    {
        await Setup();

        Assert.Equal(HardcoverKeyStatus.Rejected, (await CreateService().UpdateKey(apiKey)).Status);
        _httpTest.ShouldNotHaveMadeACall();
    }

    [Fact]
    public async Task ReportsAKeyWithoutAccessToTheCatalog()
    {
        await Setup();
        _httpTest.RespondWith("""{"error":"insufficient_scope","error_description":"...","scope":"read:catalog"}""", 403);

        Assert.Equal(new HardcoverKeyDto(false, HardcoverKeyStatus.MissingPermission), await CreateService().UpdateKey("other-key"));
    }

    [Theory]
    [InlineData("<html>Blocked</html>", 403)]
    [InlineData("""{"error":"Too Many Requests"}""", 429)]
    [InlineData("""{"error":"Service temporarily unavailable"}""", 503)]
    [InlineData("<html>Maintenance</html>", 200)]
    [InlineData("""{"errors":[{"message":"field 'search' not found"}]}""", 200)]
    [InlineData("""{"data":{"search":null}}""", 200)]
    public async Task DoesNotBlameTheKey_WhenHardcoverHasAProblem(string body, int status)
    {
        await Setup();
        _httpTest.RespondWith(body, status);

        Assert.Equal(new HardcoverKeyDto(false, HardcoverKeyStatus.Unreachable), await CreateService().UpdateKey("good-key"));
    }

    [Fact]
    public async Task KeepsTheKey_WhenHardcoverDoesNotAnswer()
    {
        await Setup();
        RespondWithBooks();
        await CreateService().UpdateKey("good-key");
        _httpTest.SimulateTimeout();

        Assert.Equal(new HardcoverKeyDto(true, HardcoverKeyStatus.Unreachable), await CreateService().CheckKey());
        Assert.True((await CreateService().GetKey()).HasKey);
    }

    [Fact]
    public async Task ReportsASavedKeyThatExpired()
    {
        await Setup();
        RespondWithBooks();
        await CreateService().UpdateKey("good-key");
        RespondWithWrongKey();

        Assert.Equal(new HardcoverKeyDto(true, HardcoverKeyStatus.Rejected), await CreateService().CheckKey());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task RemovesTheKey(string empty)
    {
        await Setup();
        RespondWithBooks();
        await CreateService().UpdateKey("good-key");

        Assert.Equal(NoKey, await CreateService().UpdateKey(empty));
        Assert.Equal(NoKey, await CreateService().GetKey());
        _httpTest.ShouldHaveMadeACall().Times(1);
    }

    private void RespondWithBooks()
    {
        _httpTest.RespondWith("""{"data":{"search":{"results":{"found":1,"hits":[{"document":{"title":"The Hobbit"}}]}}}}""");
    }

    private void RespondWithWrongKey()
    {
        _httpTest.RespondWith("""{"error":"invalid_token","error_description":"Token is not associated with a user"}""", 401);
    }

    private HardcoverService CreateService()
    {
        _context.ChangeTracker.Clear();
        return new HardcoverService(new BookSyncSettings(_unitOfWork), new HardcoverClient(), Substitute.For<ILogger<HardcoverService>>());
    }

    private async Task Setup()
    {
        (_unitOfWork, _context, _) = await CreateDatabase();
    }
}
