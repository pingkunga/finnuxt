using Xunit;
using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Auth;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Tests;

public class RegisterHandlerTests
{
    private sealed class TestDb(DbContextOptions<TestDb> o) : DbContext(o), IApplicationDbContext
    {
        public DbSet<User> Users => Set<User>();
        public DbSet<Portfolio> Portfolios => Set<Portfolio>();
        public DbSet<Asset> Assets => Set<Asset>();
        public DbSet<Transaction> Transactions => Set<Transaction>();
        public DbSet<Position> Positions => Set<Position>();
        public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    }

    private sealed class FakeHasher : IPasswordHasher
    {
        public string Hash(string password) => "h:" + password;
        public bool Verify(string password, string hash) => hash == "h:" + password;
    }

    private sealed class FakeJwt : IJwtService
    {
        public string CreateAccessToken(User user) => "jwt";
        public int AccessTokenMinutes => 15;
    }

    private static RegisterHandler Build(RegistrationOptions options)
    {
        var db = new TestDb(new DbContextOptionsBuilder<TestDb>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return new RegisterHandler(db, new FakeHasher(), new TokenIssuer(db, new FakeJwt()), options);
    }

    private static RegisterRequest Req(string? code = null) => new("a@b.com", "password1", "A", code);

    [Fact]
    public async Task Open_by_default()
    {
        var res = await Build(new RegistrationOptions()).Handle(Req(), default);
        Assert.Equal("a@b.com", res.User.Email);
    }

    [Fact]
    public async Task Closed_without_code_is_rejected()
    {
        var h = Build(new RegistrationOptions { AllowRegistration = false });
        await Assert.ThrowsAsync<RegistrationClosedException>(() => h.Handle(Req(), default));
    }

    [Fact]
    public async Task Closed_without_code_ignores_a_supplied_code()
    {
        var h = Build(new RegistrationOptions { AllowRegistration = false });
        await Assert.ThrowsAsync<RegistrationClosedException>(() => h.Handle(Req("anything"), default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong")]
    public async Task Invite_required_rejects_missing_or_wrong_code(string? code)
    {
        var h = Build(new RegistrationOptions { AllowRegistration = false, InviteCode = "secret" });
        await Assert.ThrowsAsync<RegistrationClosedException>(() => h.Handle(Req(code), default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invite_required_accepts_correct_code_regardless_of_flag(bool allow)
    {
        var h = Build(new RegistrationOptions { AllowRegistration = allow, InviteCode = "secret" });
        var res = await h.Handle(Req("secret"), default);
        Assert.Equal("a@b.com", res.User.Email);
    }

    [Fact]
    public async Task Invite_required_even_when_flag_is_open()
    {
        var h = Build(new RegistrationOptions { AllowRegistration = true, InviteCode = "secret" });
        await Assert.ThrowsAsync<RegistrationClosedException>(() => h.Handle(Req(), default));
    }
}
