using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using AdaskoTheBeAsT.Identity.Dapper.WebApi.Controllers;
using AdaskoTheBeAsT.Identity.Dapper.WebApi.Handlers;
using AdaskoTheBeAsT.Identity.Dapper.WebApi.Identity;
using AdaskoTheBeAsT.Identity.Dapper.WebApi.Mapping;
using AdaskoTheBeAsT.Identity.Dapper.WebApi.Models;
using AdaskoTheBeAsT.Identity.Dapper.WebApi.Services;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace AdaskoTheBeAsT.Identity.Dapper.WebApi.Test;

public sealed class AuthorizationTest : IClassFixture<ApiFactory>
{
    private static readonly string[] AdministratorRoles = { "Administrator" };

    private readonly ApiFactory _factory;

    public AuthorizationTest(ApiFactory factory) => _factory = factory;

    [Theory]
    [InlineData("GET", "/api/user/11111111-1111-1111-1111-111111111111")]
    [InlineData("PUT", "/api/user/11111111-1111-1111-1111-111111111111")]
    [InlineData("DELETE", "/api/user/11111111-1111-1111-1111-111111111111")]
    [InlineData("GET", "/api/role")]
    [InlineData("POST", "/api/role")]
    public async Task AnonymousAdministrationIsRejectedAsync(string method, string path)
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };
        using var response = await client.SendAsync(request, cancellationToken: TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem.Should().NotBeNull();
        problem.Status.Should().Be((int)HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AnonymousRegistrationCannotChooseRolesAsync()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var response = await client.PostAsJsonAsync("/api/user", new UserModel { Roles = AdministratorRoles }, cancellationToken: TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem.Should().NotBeNull();
        problem.Status.Should().Be((int)HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RegistrationReturnsFieldErrorsFromIdentityWithoutRequiringRolesAsync()
    {
        var handler = new Mock<IRequestHandler<CreateUserRequest, IdentityResult>>(MockBehavior.Strict);
        handler.Setup(instance => instance.HandleAsync(
                It.Is<CreateUserRequest>(request => request.UserName == "sample-user" && request.Roles.Count == 0),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(IdentityResult.Failed(
                new IdentityError { Code = "DuplicateUserName", Description = "That user name is taken." },
                new IdentityError { Code = string.Empty, Description = "Choose a different user name." }));
        await using var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton(handler.Object)));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var ct = TestContext.Current.CancellationToken;
        using var response = await client.PostAsJsonAsync("/api/user", new { UserName = "sample-user" }, ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(ct);
        problem.Should().NotBeNull();
        problem.Errors["DuplicateUserName"].Should().Equal("That user name is taken.");
        problem.Errors["identity"].Should().Equal("Choose a different user name.");
        handler.VerifyAll();
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task ValidBearerCannotManageAnotherAccountAsync(string method)
    {
        using var client = AuthenticatedClient(Guid.NewGuid());
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/user/{Guid.NewGuid()}")
        {
            Content = JsonContent.Create(new UpdateUserModel { UserName = "changed" }),
        };
        using var response = await client.SendAsync(request, cancellationToken: TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem.Should().NotBeNull();
        problem.Status.Should().Be((int)HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task OwnerCannotChangeOwnRolesAsync()
    {
        var id = Guid.NewGuid();
        using var client = AuthenticatedClient(id);
        using var response = await client.PutAsJsonAsync($"/api/user/{id}", new UpdateUserModel { Roles = AdministratorRoles }, cancellationToken: TestContext.Current.CancellationToken);
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        problem.Should().NotBeNull();
        problem.Status.Should().Be((int)HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task OwnerReadReachesHandlerAsync()
    {
        var id = Guid.NewGuid();
        var getByIdHandler = new Mock<IRequestHandler<GetUserByIdRequest, UserModel?>>(MockBehavior.Strict);
        getByIdHandler.Setup(m => m.HandleAsync(It.Is<GetUserByIdRequest>(r => r.UserId == id), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserModel { UserName = "owner" });
        var controller = new UserController(
            Mock.Of<IWebApiMapper>(MockBehavior.Strict),
            Mock.Of<IRequestHandler<CreateUserRequest, IdentityResult>>(MockBehavior.Strict),
            getByIdHandler.Object,
            Mock.Of<IRequestHandler<UpdateUserRequest, IdentityResult>>(MockBehavior.Strict),
            Mock.Of<IRequestHandler<DeleteUserRequest, IdentityResult>>(MockBehavior.Strict))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) }, "test")),
                },
            },
        };
        (await controller.GetUserByIdAsync(id)).Should().BeOfType<OkObjectResult>();
        getByIdHandler.VerifyAll();
    }

    [Fact]
    public async Task RegistrationHandlerRejectsPrivilegedRolesBeforePersistenceAsync()
    {
        var handler = new CreateUserRequestHandler(null!);
        var result = await handler.HandleAsync(new CreateUserRequest { Roles = AdministratorRoles }, CancellationToken.None);
        result.Succeeded.Should().BeFalse();
        result.Errors.Should().Contain(error => error.Code == "RoleAssignmentNotAllowed");
    }

    private HttpClient AuthenticatedClient(Guid id)
    {
        using var service = new TokenService(new TokenServiceOptions { SigningKey = _factory.SigningKey }, TimeProvider.System);
        var token = service.GenerateToken(new ApplicationUser { Id = id, UserName = "owner" }, new List<string>(), new List<Claim>());
        new JwtSecurityTokenHandler().ReadJwtToken(token.AccessToken).Subject.Should().Be(id.ToString("D"));
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return client;
    }
}
