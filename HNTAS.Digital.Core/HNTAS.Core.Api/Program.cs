using AutoMapper.Internal;
using FluentValidation;
using HNTAS.Core.Api.Authorization;
using HNTAS.Core.Api.Configuration;
using HNTAS.Core.Api.DataMigrations;
using HNTAS.Core.Api.Interfaces;
using HNTAS.Core.Api.MappingProfiles;
using HNTAS.Core.Api.Services;
using HNTAS.Core.Api.Validators.Arms;
using HNTAS.Core.Api.Validators.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using MongoDB.Driver;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.Configure<NotificationSettings>(
    builder.Configuration.GetSection("NotificationSettings"));
// Configure db settings
builder.Services.Configure<AWSDocDbSettings>(
    builder.Configuration.GetSection("AWSDocDbSettings"));

builder.Services.Configure<HntasServiceSettings>(
    builder.Configuration.GetSection("HntasService"));

builder.Configuration
    .AddJsonFile("units.json", optional: false, reloadOnChange: true);

builder.Services.Configure<UnitSettings>(builder.Configuration);

builder.Services.AddControllers()
.ConfigureApiBehaviorOptions(options =>
{
    options.ClientErrorMapping[StatusCodes.Status400BadRequest].Link = null;
    options.ClientErrorMapping[StatusCodes.Status404NotFound].Link = null;
    options.ClientErrorMapping[StatusCodes.Status500InternalServerError].Link = null;
    options.ClientErrorMapping[StatusCodes.Status503ServiceUnavailable].Link = null;
    // This stops the RFC link from appearing for 400 errors
});

builder.Services
.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
.AddJwtBearer(options =>
{
    var jwtSecret = Environment.GetEnvironmentVariable("JWT_SECRET");

    if (string.IsNullOrWhiteSpace(jwtSecret))
    {
        throw new InvalidOperationException("JWT_SECRET environment variable is not configured.");
    }

    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,

        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidAudience = builder.Configuration["Jwt:Audience"],

        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
    };

    options.Events = new JwtBearerEvents
    {
        OnAuthenticationFailed = context =>
        {
            Console.WriteLine($"AUTH FAILED: {context.Exception.ToString()}");

            return Task.CompletedTask;
        },

        OnTokenValidated = async context =>
        {
            var principal = context.Principal;

            var userId = principal?.FindFirst(SecurityConstants.Claims.UserId)?.Value;

            var oneLoginId = principal?
                .FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (string.IsNullOrWhiteSpace(oneLoginId))
            {
                context.Fail("Missing One Login ID claim.");
                return;
            }

            // Allow unregistered users through for registration journeys.
            if (string.IsNullOrWhiteSpace(userId))
                return;

            var userService = context.HttpContext.RequestServices
                .GetRequiredService<IUserService>();

            var user = await userService.GetByIdAsync(userId);

            if (user == null)
            {
                context.Fail("User not found.");
                return;
            }

            // Replace OneLoginId with your actual user property.
            if (!string.Equals(
                user.OneLoginId,
                oneLoginId,
                StringComparison.Ordinal))
            {
                context.Fail("One Login ID mismatch.");
                return;
            }

            var identity = principal?.Identity as ClaimsIdentity;

            if (identity == null)
            {
                context.Fail("Invalid claims identity.");
                return;
            }

            var hasRoleMappings = user.RoleMappings?.Any() == true;
            var hasLegacyData = (user.Roles?.Any() == true) || (user.HnRoleMappings?.Any() == true);

            if (hasRoleMappings)
            {
                foreach (var mapping in user.RoleMappings!)
                {
                    var roleMappingClaim = new
                    {
                        mapping.OrgId,
                        mapping.HnId,
                        Role = mapping.Role.ToString()
                    };

                    identity.AddClaim(new Claim(
                        SecurityConstants.Claims.RoleMapping,
                        JsonSerializer.Serialize(roleMappingClaim)));
                }

                identity.AddClaim(new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.RoleMappings));
            }
            else if (!hasLegacyData && builder.Configuration.GetValue<bool>("FeatureFlags:UseRoleMappings"))
            {
                // Existing user with no RoleMappings and no legacy roles/HN mappings
                identity.AddClaim(new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.RoleMappings));
            }
            else
            {
                // Legacy user: skip RoleMapping claims for now
                identity.AddClaim(new Claim(SecurityConstants.Claims.AuthorizationModel, SecurityConstants.AuthorizationModels.Legacy));
            }
        },

        OnChallenge = context =>
        {
            Console.WriteLine($"CHALLENGE: {context.Error} {context.ErrorDescription}");

            return Task.CompletedTask;
        }
    };
});

// Register AutoMapper, scan for profiles, and apply global recursion protection

const int MaxMappingDepth = 64;

builder.Services.AddAutoMapper(cfg =>
{
    cfg.AddMaps(typeof(UserMappingProfile).Assembly);

    // Mitigate CVE-2026-32933 by forcing a max depth limit across all mappings
    cfg.Internal().ForAllMaps((_, mapExpr) =>
    {
        mapExpr.MaxDepth(MaxMappingDepth);
    });
});

builder.Services.AddSingleton<IUserService, UserService>();
builder.Services.AddSingleton<IOrganisationService, OrganisationService>();
builder.Services.AddScoped<IInvitationService, InvitationService>();
builder.Services.AddSingleton<ICounterService, CounterService>();
builder.Services.AddSingleton<ISoaService, SoaService>();
builder.Services.AddSingleton<IGovUkNotifyService, GovUkNotifyService>();
builder.Services.AddSingleton<IHeatNetworkService, HeatNetworkService>();
builder.Services.AddSingleton<IEmailService, EmailService>();
builder.Services.AddScoped<IFeedbackService, FeedbackService>();
builder.Services.AddSingleton<ICountryAndTerritoryService, CountryAndTerritoryService>();
builder.Services.AddSingleton<IAssessorService, AssessorService>();
builder.Services.AddSingleton<IAuditService, AuditService>();
builder.Services.AddScoped<IArmsKpiService, ArmsKpiService>();
builder.Services.AddScoped<INotificationHistoryService, NotificationHistoryService>();
builder.Services.AddScoped<IKpiRuleValidator, KpiRuleValidator>();
builder.Services.AddScoped<IHeatNetworkValidator, HeatNetworkValidator>();
builder.Services.AddScoped<IKpiSubmissionAuditService, KpiSubmissionAuditService>();
builder.Services.AddScoped<ISuperUserService, SuperUserService>();
builder.Services.AddScoped<IArmsPowerBiService, ArmsPowerBiService>();
builder.Services.AddSingleton<IUnitService, UnitService>();
builder.Services.AddSingleton<IFuelTypeService, FuelTypeService>();
builder.Services.AddSingleton<IHeatRecoverySourceService, HeatRecoverySourceService>();
builder.Services.AddHttpContextAccessor();
// Custom authorization logic for role-based access control, policies, and handlers
builder.Services.AddApplicationAuthorization();

//Data Migrations
builder.Services.AddScoped<IDataMigration, CreateMongoIndexes>();
builder.Services.AddScoped<IDataMigration, SeedCountriesAndTerritories>();
builder.Services.AddScoped<IDataMigration, SeedFuelTypes>();
builder.Services.AddScoped<IDataMigration, SeedHeatRecoverySources>();

if (!builder.Environment.IsEnvironment("prod") &&
    !builder.Environment.IsEnvironment("qa"))
{
    builder.Services.AddScoped<IDataMigration, SeedAssessors>();
}

builder.Services.Configure<AWSDocDbSettings>(
    builder.Configuration.GetSection("AWSDocDbSettings"));

builder.Services.Configure<ArmsSettings>(
    builder.Configuration.GetSection("ArmsSettings"));

builder.Services.AddSingleton<IMongoClient>(sp =>
{
    var connectionString = Environment.GetEnvironmentVariable("DOCUMENT_DB_CONNECTION_STRING");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("DOCUMENT_DB_CONNECTION_STRING environment variable is not set.");
    }

    return new MongoClient(connectionString); // Only ONE client instance created
});

builder.Services.AddSingleton<IMongoDatabase>(sp =>
{
    var client = sp.GetRequiredService<IMongoClient>();
    var dbSettings = sp.GetRequiredService<IOptions<AWSDocDbSettings>>().Value;

    return client.GetDatabase(dbSettings.DatabaseName);
});


builder.Services.AddSingleton<INotificationClientWrapper>(sp =>
{
    var apiKey = Environment.GetEnvironmentVariable("GOV_NOTIFY_API_KEY");

    if (string.IsNullOrEmpty(apiKey))
        throw new InvalidOperationException("GOV_NOTIFY_API_KEY is not configured.");

    return new NotificationClientService(apiKey);
});



builder.Services.AddHttpClient();
builder.Services.AddScoped<ICarbonCalculatorService, CarbonCalculatorService>();
builder.Services.AddScoped<ICsvImportService, CsvImportService>();

builder.Services.AddScoped<ISubmissionCCService, SubmissionCCService>();
builder.Services.AddScoped<ICarbonCalculatorRuleValidation, CarbonCalculatorRuleValidation>();

// Register FluentValidation validators
builder.Services.AddValidatorsFromAssemblyContaining<KpiSubmissionRequestValidator>();
builder.Services.AddValidatorsFromAssemblyContaining<KpiSubmissionRequestV2Validator>();

builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.PropertyNameCaseInsensitive = true;
});

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var problemErrors = new Dictionary<string, string[]>();

            foreach (var entry in context.ModelState)
            {
                // 1. Skip the internal "request" parameter error
                if (entry.Key.Equals("request", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var errorMessages = entry.Value.Errors.Select(e =>
                {
                    // 2. Handle the Unmapped Member error (as we did before)
                    if (e.ErrorMessage.Contains("could not be mapped to any .NET member"))
                    {
                        return "Unknown or unexpected property detected in the JSON request.";
                    }
                    return e.ErrorMessage;
                }).ToArray();

                if (errorMessages.Any())
                {
                    // 3. Clean up the key names (e.g., "meta_data.prop" instead of "$.meta_data.prop")
                    var cleanKey = entry.Key.Replace("$.", "");
                    problemErrors.Add(cleanKey, errorMessages);
                }
            }

            // 4. If the only error was a missing body, provide a clear top-level message
            if (!problemErrors.Any() && !context.ModelState.IsValid)
            {
                return new BadRequestObjectResult(new ProblemDetails
                {
                    Title = "Bad Request",
                    Status = StatusCodes.Status400BadRequest,
                    Detail = "The request body is missing, empty, or not a valid JSON object."
                });
            }

            var problemDetails = new ValidationProblemDetails(problemErrors)
            {
                Title = "Invalid Request Structure",
                Status = StatusCodes.Status400BadRequest,
                Detail = "The submission contains properties that are not part of the HNTAS schema.",
                Instance = context.HttpContext.Request.Path
            };

            return new BadRequestObjectResult(problemDetails);
        };
    });

// Ensure FluentValidation uses JSON property names in error messages
builder.Services.UseJsonPropertyNames();

// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi("HNTAS.Core.Api", options =>
{
    options.AddDocumentTransformer((document, context, cancellationToken) =>
    {
        document.Components ??= new OpenApiComponents();

        // 1. Define Bearer Token security scheme for Swagger UI
        document.Components.SecuritySchemes.Add("Bearer", new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = JwtBearerDefaults.AuthenticationScheme,
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Name = "Authorization",
            Description = "Enter your Bearer token"
        });

        return Task.CompletedTask;
    });

    // 2. Apply security requirement ONLY to endpoints requiring authorization
    options.AddOperationTransformer((operation, context, cancellationToken) =>
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;

        var hasAuthorize = metadata.OfType<IAuthorizeData>().Any();
        var hasAllowAnonymous = metadata.OfType<IAllowAnonymous>().Any();

        if (hasAuthorize && !hasAllowAnonymous)
        {
            operation.Security ??= new List<OpenApiSecurityRequirement>();
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecurityScheme
                    {
                        Reference = new OpenApiReference
                        {
                            Type = ReferenceType.SecurityScheme,
                            Id = "Bearer"
                        }
                    },
                    Array.Empty<string>()
                }
            });
        }

        return Task.CompletedTask;
    });
});


var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var serviceProvider = scope.ServiceProvider;

    var awsDocDbSettings = serviceProvider.GetRequiredService<IOptions<AWSDocDbSettings>>();
    var logger = serviceProvider.GetRequiredService<ILogger<SeedCountriesAndTerritories>>();

    var migrations = serviceProvider.GetServices<IDataMigration>();

    foreach (var migration in migrations)
    {
        try
        {
            await migration.RunAsync();
        }
        catch (Exception ex)
        {
            var prologger = serviceProvider.GetRequiredService<ILogger<Program>>();
            prologger.LogError(ex, "Error running migration: {MigrationName}", migration.GetType().Name);
            throw;
        }
    }
}

// Configure the HTTP request pipeline.
if (builder.Environment.EnvironmentName == "Local")
{
    app.MapOpenApi();

    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/HNTAS.Core.Api.json", "HNTAS Core API v1");
    });
}

app.UseHttpsRedirection();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

[ExcludeFromCodeCoverage]
public partial class Program { }
