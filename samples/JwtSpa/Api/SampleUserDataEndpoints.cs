using System.IdentityModel.Tokens.Jwt;
using AdaskoTheBeAsT.Identity.Dapper.AspNetCore.UserData;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace JwtSpa.Api;

internal static class SampleUserDataEndpoints
{
    internal static void MapSampleUserData(this RouteGroupBuilder group)
    {
        group.RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme });
        group.AddEndpointFilter(ResolveOwnerAsync);

        group.MapGet("/profile", GetProfileAsync);
        group.MapPut("/profile", SaveProfileAsync);
        group.MapGet("/notes", static (HttpContext context) => Results.Ok(SampleNoteResolver.List(OwnerId(context))));
        group.MapGet("/folders", ListRootAsync);
        group.MapGet("/folders/{folderId:guid}", ListFolderAsync);
        group.MapPost("/folders", CreateFolderAsync);
        group.MapPut("/folders/{folderId:guid}/name", RenameFolderAsync);
        group.MapPut("/folders/{folderId:guid}/parent", MoveFolderAsync);
        group.MapDelete("/folders/{folderId:guid}", DeleteFolderAsync);
        group.MapPost("/folders/{folderId:guid}/items", LinkAsync);
        group.MapPost("/folders/{folderId:guid}/items/unlink", UnlinkAsync);
        group.MapDelete("/folders/{folderId:guid}/items", ClearItemsAsync);
    }

    private static async ValueTask<object?> ResolveOwnerAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var context = invocation.HttpContext;
        var subject = context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var users = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = subject is null ? null : await users.FindByIdAsync(subject).ConfigureAwait(false);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        context.Response.Headers.CacheControl = "no-store";
        context.Features.Set(new UserDataOwner(user.Id));
        return await next.Invoke(invocation).ConfigureAwait(false);
    }

    private static async Task<IResult> GetProfileAsync(
        HttpContext context,
        IUserProfileStore<Guid, SampleUserProfile> store,
        CancellationToken cancellationToken)
    {
        var profile = await store.GetAsync(OwnerId(context), cancellationToken).ConfigureAwait(false);
        return profile is null ? Results.NotFound() : Results.Ok(profile);
    }

    private static async Task<IResult> SaveProfileAsync(
        HttpContext context,
        IUserProfileStore<Guid, SampleUserProfile> store,
        SaveProfileRequest body,
        CancellationToken cancellationToken)
    {
        var result = await store.SaveAsync(OwnerId(context), body.Profile, body.ExpectedRevision, cancellationToken).ConfigureAwait(false);
        return result.Status == UserDataStatus.Success ? Results.Ok(result.Profile) : StatusResult(result.Status);
    }

    private static Task<IResult> ListRootAsync(HttpContext context, IUserFolderStore<Guid> store, CancellationToken cancellationToken)
        => ListAsync(context, store, folderId: null, cancellationToken);

    private static Task<IResult> ListFolderAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid folderId, CancellationToken cancellationToken)
        => ListAsync(context, store, folderId, cancellationToken);

    private static async Task<IResult> ListAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid? folderId, CancellationToken cancellationToken)
    {
        var contents = await store.ListAsync(OwnerId(context), folderId, cancellationToken).ConfigureAwait(false);
        return contents is null ? Results.NotFound() : Results.Ok(contents);
    }

    private static async Task<IResult> CreateFolderAsync(
        HttpContext context, IUserFolderStore<Guid> store, CreateFolderRequest body, CancellationToken cancellationToken)
    {
        var result = await store.CreateAsync(OwnerId(context), body.ParentFolderId, body.Name, cancellationToken).ConfigureAwait(false);
        return result.Status == UserDataStatus.Success
            ? Results.Created($"/api/me/folders/{result.FolderId:D}", new { result.FolderId })
            : StatusResult(result.Status);
    }

    private static async Task<IResult> RenameFolderAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid folderId, RenameFolderRequest body, CancellationToken cancellationToken)
        => StatusResult(await store.RenameAsync(OwnerId(context), folderId, body.Name, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> MoveFolderAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid folderId, MoveFolderRequest body, CancellationToken cancellationToken)
        => StatusResult(await store.MoveAsync(OwnerId(context), folderId, body.ParentFolderId, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> DeleteFolderAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid folderId, CancellationToken cancellationToken)
        => StatusResult(await store.DeleteAsync(OwnerId(context), folderId, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> LinkAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid folderId, EntityReference body, CancellationToken cancellationToken)
        => StatusResult(await store.LinkAsync(OwnerId(context), folderId, body, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> UnlinkAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid folderId, EntityReference body, CancellationToken cancellationToken)
        => StatusResult(await store.UnlinkAsync(OwnerId(context), folderId, body, cancellationToken).ConfigureAwait(false));

    private static async Task<IResult> ClearItemsAsync(
        HttpContext context, IUserFolderStore<Guid> store, Guid folderId, CancellationToken cancellationToken)
        => StatusResult(await store.ClearItemsAsync(OwnerId(context), folderId, cancellationToken).ConfigureAwait(false));

    private static Guid OwnerId(HttpContext context)
        => context.Features.Get<UserDataOwner>()!.Id;

    private static IResult StatusResult(UserDataStatus status)
        => status switch
        {
            UserDataStatus.Success => Results.NoContent(),
            UserDataStatus.NotFound => Results.NotFound(),
            UserDataStatus.Conflict => Results.Conflict(),
            _ => Results.BadRequest(),
        };

    private sealed record UserDataOwner(Guid Id);

    private sealed record SaveProfileRequest(SampleUserProfile Profile, Guid? ExpectedRevision);

    private sealed record CreateFolderRequest(string Name, Guid? ParentFolderId);

    private sealed record RenameFolderRequest(string Name);

    private sealed record MoveFolderRequest(Guid? ParentFolderId);
}
