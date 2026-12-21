using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Shared;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ServiceA.Documentation;

public sealed class BookingExamplesOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath ?? "";
        if (!path.StartsWith("transactions", StringComparison.OrdinalIgnoreCase))
            return;

        var method = context.ApiDescription.HttpMethod?.ToUpperInvariant();
        var requestExample = new OpenApiObject
        {
            ["resourceId"] = new OpenApiString("4332-R1"),
            ["seats"] = new OpenApiInteger(method == "PUT" ? 3 : 2)
        };

        if (operation.RequestBody?.Content.TryGetValue("application/json", out var request) == true)
            request.Example = requestExample;

        var bookingExample = new OpenApiObject
        {
            ["id"] = new OpenApiString("76597dde-f7f0-40d6-ba36-68d510058fa6"),
            ["resourceId"] = new OpenApiString("4332-R1"),
            ["seats"] = new OpenApiInteger(method == "PUT" ? 3 : 2)
        };

        if (method is "POST" or "GET" or "PUT")
        {
            var status = method == "POST" ? "201" : "200";
            if (method == "POST")
                operation.Responses.Remove("200");

            operation.Responses[status] = new OpenApiResponse
            {
                Description = method == "POST" ? "Booking created" : "Booking returned",
                Content = new Dictionary<string, OpenApiMediaType>
                {
                    ["application/json"] = new()
                    {
                        Schema = context.SchemaGenerator.GenerateSchema(typeof(Booking), context.SchemaRepository),
                        Example = bookingExample
                    }
                }
            };
        }

        if (method == "DELETE")
        {
            operation.Responses.Remove("200");
            operation.Responses["204"] = new OpenApiResponse { Description = "Booking cancelled" };
        }

        if (method is "POST" or "PUT")
            operation.Responses.TryAdd("400", new OpenApiResponse { Description = "Invalid booking input" });
        if (method is "GET" or "PUT" or "DELETE")
            operation.Responses.TryAdd("404", new OpenApiResponse { Description = "Booking not found" });
        operation.Responses.TryAdd("503", new OpenApiResponse { Description = "Capacity service unavailable" });
    }
}
