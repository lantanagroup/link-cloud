using Confluent.Kafka;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Filters;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Data.Entities;
using LantanaGroup.Link.Tenant.Entities;
using LantanaGroup.Link.Tenant.Models;
using LantanaGroup.Link.Tenant.Services;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using static LantanaGroup.Link.Shared.Application.Extensions.Security.BackendAuthenticationServiceExtension;

namespace LantanaGroup.Link.Tenant.Controllers
{
    [Route("api/[controller]")]
    [Authorize(Policy = PolicyNames.IsLinkAdmin)]
    [ApiController]
    public class VendorController : ControllerBase
    {
        private readonly IVendorManager _vendorManager;
        private readonly IVendorQueries _vendorQueries;
        private readonly ILogger<VendorController> _logger;

        public VendorController(ILogger<VendorController> logger,
            IVendorManager vendorManager, IVendorQueries vendorQueries)
        {
            _vendorManager = vendorManager;
            _vendorQueries = vendorQueries;
            _logger = logger;
        }

        /// <summary>
        /// The request's audit context. Null when the controller is constructed directly, outside a
        /// request.
        /// </summary>
        private IAuditContext? Audit => HttpContext?.RequestServices?.GetService<IAuditContext>();

        [HttpGet("{id}")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(VendorModel))]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<VendorModel>> Get(string id)
        {
            try
            {
                if(Guid.TryParse(id, out Guid parsedId) == false)
                {
                    return NotFound();
                }

                var vendor = await _vendorQueries.GetVendor(parsedId);
                if(vendor == null)
                {
                    return NotFound();
                }
                return Ok(vendor);
            }
            catch (Exception ex)
            {
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        }

        [HttpGet()]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(IEnumerable<VendorModel>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<IEnumerable<VendorModel>>> GetAll()
        {
            try
            {
                return Ok(await _vendorQueries.GetAll());
            }
            catch (Exception ex)
            {
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        }

        [HttpPost]
        [Auditable(AuditEventType.Create, "Vendor")]
        [ValidateAntiForgeryOrBearerToken]
        [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(VendorModel))]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<VendorModel>> Post(CreateVendorModel createVendorModel)
        {
            try
            {
                var newVendor = await _vendorManager.CreateVendorAsync(new VendorModel
                {
                    Name = createVendorModel.Name,
                    Authentication = createVendorModel.Authentication
                });

                //a vendor is not facility-scoped, so the event carries no facility; its own id is
                //only known once it is created.
                if (Audit is { } audit)
                {
                    audit.RecordId = newVendor.Id.ToString();
                }

                return CreatedAtAction(nameof(Get), new { id = newVendor.Id }, newVendor);
            }
            catch (VendorNameInUseException ex)
            {
                //Problem Details, so the reason reaches a client on `detail`. A bare Conflict() carries
                //none, and the service then fills in its generic "An error occured in our API" text.
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch (InvalidOperationException ex)
            {
                return Conflict();
            }
            catch (Exception ex)
            {
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        }

        [HttpPut("{id}")]
        [Auditable(AuditEventType.Update, "Vendor")]
        [ValidateAntiForgeryOrBearerToken]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(VendorModel))]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<VendorModel>> Put(string id, UpdateVendorModel updateVendorModel, CancellationToken cancellationToken = default)
        {
            try
            {
                if(Guid.TryParse(id, out Guid parsedId) == false)
                {
                    return BadRequest();
                }
                var existingVendor = await _vendorQueries.GetVendor(parsedId);
                if (existingVendor == null)
                {
                    return BadRequest();
                }
                
                var vendorModel = new VendorModel
                {
                    Id = existingVendor.Id,
                    Name = updateVendorModel.Name,
                    Authentication = updateVendorModel.Authentication
                };
                var updatedVendor = await _vendorManager.UpdateVendorAsync(parsedId, vendorModel, cancellationToken);
                return Ok(updatedVendor);
            }
            catch (VendorNameInUseException ex)
            {
                //renaming a vendor to a name another vendor has is a conflict, as creating one with
                //that name is. Problem Details, so the reason reaches a client on `detail`.
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch (Exception ex)
            {
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        }

        [HttpDelete("{id}")]
        [Auditable(AuditEventType.Delete, "Vendor")]
        [ValidateAntiForgeryOrBearerToken]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Delete(string id, CancellationToken cancellationToken = default)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(id))
                {
                    return BadRequest();
                }

                if (Guid.TryParse(id, out var parsedId) == false)
                {
                    return BadRequest();
                }
                
                if(await _vendorQueries.GetVendor(parsedId) == null)
                {
                    return BadRequest();
                }
                await _vendorManager.DeleteVendorAsync(parsedId, cancellationToken);

                return NoContent();
            }
            catch (VendorVersionInUseException ex)
            {
                //a refused delete is a conflict. Problem Details, as the other services answer a
                //409 with, so the reason reaches a client on `detail` alongside a traceId.
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch (Exception ex)
            {
                //a 500 here is the database refusing something; record what it was, because the
                //response carries only the message and the logs are where it gets diagnosed.
                _logger.LogError(ex, "Exception encountered in VendorController.Delete");
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status500InternalServerError);
            }
        }
    }
}