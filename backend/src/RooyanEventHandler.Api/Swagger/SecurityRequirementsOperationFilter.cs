using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace RooyanEventHandler.Api.Swagger;

/// <summary>
/// Marks every operation as requiring BOTH auth surfaces so Swagger UI sends
/// them after the Authorize dialog is filled:
/// - platform endpoints: Bearer JWT
/// - bot endpoints: X-Client-Id / X-Client-Secret headers (+ acting-user headers)
/// Implemented as an operation filter because it must adapt to Microsoft.OpenApi v2 types.
/// </summary>
public sealed class SecurityRequirementsOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;

        // Platform scope → JWT bearer.
        if (metadata.OfType<AuthorizeAttribute>().Any(a => a.Policy == "PlatformScope"))
        {
            operation.Security =
            [
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = []
                }
            ];
            return;
        }

        // Bot scope → credential headers entered manually per-request today.
        if (metadata.OfType<AuthorizeAttribute>().Any(a => a.Policy == "BotScope"))
        {
            operation.Security =
            [
                new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("BotHeaders", context.Document)] = []
                }
            ];

            // Document the remaining bot headers so testers remember them.
            operation.Parameters ??= [];
            if (!operation.Parameters.Any(p => p.Name == "X-Client-Secret"))
            {
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = "X-Client-Secret",
                    In = ParameterLocation.Header,
                    Required = false,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                    Description = "Client secret paired with X-Client-Id"
                });
            }

            operation.Parameters.Add(new OpenApiParameter
            {
                Name = "X-Actor-Telegram-Id",
                In = ParameterLocation.Header,
                Required = false,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                Description = "Acting Telegram user id (admin or end user)"
            });
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = "X-Actor-Type",
                In = ParameterLocation.Header,
                Required = false,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                Description = "Actor type; admin claims are verified server-side"
            });
        }
    }
}


