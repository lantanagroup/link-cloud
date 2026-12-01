using LantanaGroup.Link.Account.Application.Interfaces.Presentation;
using LantanaGroup.Link.Account.Application.Models;
using LantanaGroup.Link.Account.Application.Models.Role;
using LantanaGroup.Link.Account.Infrastructure.Logging;
using LantanaGroup.Link.Account.Presentation.Endpoints.Role.Handlers;
using LantanaGroup.Link.Shared.Application.Filters;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using Link.Authorization.Permissions;
using Link.Authorization.Policies;

namespace LantanaGroup.Link.Account.Presentation.Endpoints.Role
{
    public class RoleEndpoints : IApi
    {
        private readonly ILogger<RoleEndpoints> _logger;

        public RoleEndpoints(ILogger<RoleEndpoints> logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public void RegisterEndpoints(IEndpointRouteBuilder app)
        {
            var roleEndpoints = app.MapGroup("/api/account/")
                .RequireAuthorization([PolicyNames.IsLinkAdmin])
                .WithTags("Role");

            #region Queries

            roleEndpoints.MapGet("/role/{id}", GetRoleById.Handle)
                //.RequireAuthorization([nameof(LinkSystemPermissions.CanViewAccounts)])
                .Produces<LinkRoleModel>(StatusCodes.Status200OK)
                .Produces(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .Produces(StatusCodes.Status404NotFound)
                .ProducesProblem(StatusCodes.Status500InternalServerError)
                .WithSummary("Get role by id")
                .WithDescription("Retrieves information about a role with the id provided");

            roleEndpoints.MapGet("/role/name/{name}", GetRoleByName.Handle)
                //.RequireAuthorization([nameof(LinkSystemPermissions.CanViewAccounts)])
                .Produces<LinkRoleModel>(StatusCodes.Status200OK)
                .Produces(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .Produces(StatusCodes.Status404NotFound)
                .ProducesProblem(StatusCodes.Status500InternalServerError)
                .WithSummary("Get role by name")
                .WithDescription("Retrieves information about a role with the name provided");

            roleEndpoints.MapGet("/role", GetRoleList.Handle)
                //.RequireAuthorization([nameof(LinkSystemPermissions.CanViewAccounts)])
                .Produces<ListRoleModel>(StatusCodes.Status200OK)
                .Produces(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .Produces(StatusCodes.Status404NotFound)
                .ProducesProblem(StatusCodes.Status500InternalServerError)
                .WithSummary("Get all roles")
                .WithDescription("Retrieves all roles");


            #endregion

            #region Commands

            roleEndpoints.MapPost("/role", CreateNewRole.Handle)
                //.RequireAuthorization([nameof(LinkSystemPermissions.CanAdministerAccounts)])
                .AddEndpointFilter<ValidationFilter<LinkRoleModel>>()
                .Produces<LinkRoleModel>(StatusCodes.Status201Created)
                .Produces<ValidationFailureResponse>(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .ProducesProblem(StatusCodes.Status500InternalServerError)
                .WithSummary("Create role")
                .WithDescription("Creates a new role");

            roleEndpoints.MapPut("/role/{id}", UpdateExistingRole.Handle)
                //.RequireAuthorization([nameof(LinkSystemPermissions.CanAdministerAccounts)])
                .AddEndpointFilter<ValidationFilter<LinkRoleModel>>()
                .Produces(StatusCodes.Status204NoContent)
                .Produces<ValidationFailureResponse>(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .Produces(StatusCodes.Status404NotFound)
                .ProducesProblem(StatusCodes.Status500InternalServerError)
                .WithSummary("Update role")
                .WithDescription("Updates an existing role");

            roleEndpoints.MapDelete("/role/{id}", DeleteExistingRole.Handle)
                //.RequireAuthorization([nameof(LinkSystemPermissions.CanAdministerAccounts)])
                .Produces(StatusCodes.Status204NoContent)
                .Produces(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .Produces(StatusCodes.Status404NotFound)
                .ProducesProblem(StatusCodes.Status500InternalServerError)
                .WithSummary("Delete role")
                .WithDescription("Deletes an existing role");

            roleEndpoints.MapPut("/role/{id}/claims", UpdateRoleClaims.Handle)
                //.RequireAuthorization([nameof(LinkSystemPermissions.CanAdministerAccounts)])
                .AddEndpointFilter<ValidationFilter<LinkClaimsModel>>()
                .Produces<LinkRoleModel>(StatusCodes.Status200OK)
                .Produces<ValidationFailureResponse>(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status401Unauthorized)
                .Produces(StatusCodes.Status403Forbidden)
                .Produces(StatusCodes.Status404NotFound)
                .ProducesProblem(StatusCodes.Status500InternalServerError)
                .WithSummary("Update role claims")
                .WithDescription("Updates the claims for an existing role");

            #endregion

            _logger.LogApiRegistration(nameof(RoleEndpoints));
        }
    }
}
