using System.Reflection;
using Jellyfin.Plugin.SmartLists.Api.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Jellyfin.Plugin.SmartLists.Tests.Contracts;

/// <summary>
/// Structural guards on the plugin's MVC controllers, read by reflection off the same attributes
/// ASP.NET Core reads at startup. No request is executed; the point is that the security- and
/// routing-relevant shape of the API cannot change without a test changing with it:
///   * which authorization each controller sits behind (admin policy vs. any signed-in user);
///   * exactly which actions opt out of it with [AllowAnonymous];
///   * CLAUDE.md "Multipart uploads break OpenAPI if bound wrong": [FromForm] on an IFormFile
///     downgrades its binding source to Form, Swashbuckle throws, and /api-docs/openapi.json returns
///     500 for the whole Jellyfin server - not just this plugin;
///   * every public method is a routed action with exactly one verb - a public helper without one
///     would answer every verb on the controller's base route.
/// Two actions sharing verb + route are not checked here: analyzer ASP0023 already fails the plugin
/// build on that (warnings are errors), parameter renames and casing differences included.
/// [RequireUserPageAccess] on UserSmartListController is pinned in RequireUserPageAccessAttributeTests.
/// </summary>
public class ControllerContractTests
{
    /// <summary>
    /// The [Authorize] policy each controller must carry; null means plain [Authorize] (any
    /// signed-in user). Keyed by every controller in the assembly, so a new controller fails
    /// <see cref="EveryControllerInThePluginAssembly_HasAnExpectedAuthorization"/> until it is added here.
    /// </summary>
    private static readonly Dictionary<Type, string?> ExpectedPolicy = new()
    {
        [typeof(SmartListController)] = "RequiresElevation",
        // Page access is enforced per request by the [RequireUserPageAccess] filter.
        [typeof(UserSmartListController)] = null,
        // GetUserPlaylistsPage evaluates UserPageAccess itself and serves a "disabled" page.
        [typeof(UserPagesController)] = null,
    };

    /// <summary>
    /// Both are the image preview URL that config-images.js hands to the browser as a plain image
    /// URL, which cannot carry the Jellyfin auth header. Validated against path traversal in the
    /// action itself.
    /// </summary>
    private static readonly string[] ExpectedAnonymousActions =
    [
        "SmartListController.GetImageFile",
        "UserSmartListController.GetImageFile",
    ];

    /// <summary>
    /// What ASP.NET Core treats as a controller: a public, concrete, non-generic class deriving from
    /// ControllerBase or named *Controller (the [Controller]/[NonController] attributes are unused here).
    /// </summary>
    private static IReadOnlyList<Type> DiscoveredControllers() =>
        typeof(Plugin).Assembly.GetTypes()
            .Where(t => t.IsClass && t.IsPublic && !t.IsAbstract && !t.ContainsGenericParameters)
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) || t.Name.EndsWith("Controller", StringComparison.Ordinal))
            .ToList();

    /// <summary>
    /// Every public instance method declared on the controller. ASP.NET Core exposes all of these
    /// as actions unless marked [NonAction] - a public helper is an endpoint.
    /// </summary>
    private static IEnumerable<MethodInfo> Actions(Type controller) =>
        controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && !m.IsDefined(typeof(NonActionAttribute), inherit: true));

    private static IEnumerable<MethodInfo> AllActions() => ExpectedPolicy.Keys.SelectMany(Actions);

    private static string Describe(MethodInfo action) => action.DeclaringType!.Name + "." + action.Name;

    private static bool IsFormFile(Type type) =>
        typeof(IFormFile).IsAssignableFrom(type) || typeof(IEnumerable<IFormFile>).IsAssignableFrom(type);

    [Fact]
    public void EveryControllerInThePluginAssembly_HasAnExpectedAuthorization()
    {
        var discovered = DiscoveredControllers();
        Assert.Contains(typeof(SmartListController), discovered); // anti-vacuity: discovery works
        Assert.Equal(
            ExpectedPolicy.Keys.Select(t => t.Name).Order(),
            discovered.Select(t => t.Name).Order());

        foreach (var (controller, policy) in ExpectedPolicy)
        {
            var authorize = Assert.Single(controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true));
            Assert.True(policy == authorize.Policy, $"{controller.Name}: expected policy '{policy ?? "<none>"}', found '{authorize.Policy ?? "<none>"}'.");
            Assert.Null(authorize.Roles);
            Assert.Null(authorize.AuthenticationSchemes);
            Assert.False(controller.GetCustomAttributes(inherit: true).OfType<IAllowAnonymous>().Any(), $"{controller.Name} is [AllowAnonymous] as a whole.");
        }
    }

    [Fact]
    public void OnlyTheImageFileEndpoints_AllowAnonymousAccess()
    {
        var anonymous = AllActions()
            .Where(a => a.GetCustomAttributes(inherit: true).OfType<IAllowAnonymous>().Any())
            .Select(Describe)
            .Order(StringComparer.Ordinal);

        Assert.Equal(ExpectedAnonymousActions, anonymous);
    }

    [Fact]
    public void NoUploadedFileParameter_IsBoundWithFromForm()
    {
        var uploads = AllActions()
            .SelectMany(a => a.GetParameters().Where(p => IsFormFile(p.ParameterType)).Select(p => (Action: a, Parameter: p)))
            .ToList();
        Assert.Contains(uploads, u => u.Action.Name == "UploadImage"); // anti-vacuity

        // Checks the binding source, not just the attribute type: anything that sets it to Form
        // ([FromForm] or a custom IBindingSourceMetadata) triggers the same Swashbuckle failure.
        var formBound = uploads
            .Where(u => u.Parameter.GetCustomAttributes(inherit: true).OfType<IBindingSourceMetadata>()
                .Any(m => m.BindingSource == BindingSource.Form))
            .Select(u => Describe(u.Action) + "(" + u.Parameter.Name + ") is bound from Form; drop [FromForm] and keep it a bare IFormFile");

        ContractAssert.None(formBound);
    }

    [Fact]
    public void EveryActionTakingAnUploadedFile_ConsumesMultipartFormData()
    {
        var uploadActions = AllActions()
            .Where(a => a.GetParameters().Any(p => IsFormFile(p.ParameterType)))
            .ToList();
        Assert.NotEmpty(uploadActions); // anti-vacuity

        var missing = uploadActions
            .Where(a => !a.GetCustomAttributes<ConsumesAttribute>(inherit: true)
                .SelectMany(c => c.ContentTypes)
                .Contains("multipart/form-data", StringComparer.OrdinalIgnoreCase))
            .Select(a => Describe(a) + " takes an uploaded file but lacks [Consumes(\"multipart/form-data\")]");

        ContractAssert.None(missing);
    }

    [Fact]
    public void EveryPublicAction_HasExactlyOneHttpVerbAttribute()
    {
        Assert.True(AllActions().Count() > 40, "Found only " + AllActions().Count() + " actions - is discovery broken?");

        var wrong = AllActions()
            .Select(a => (Action: a, Verbs: a.GetCustomAttributes(inherit: true).OfType<IActionHttpMethodProvider>().Count()))
            .Where(x => x.Verbs != 1)
            .Select(x => $"{Describe(x.Action)} has {x.Verbs} HTTP verb attributes");

        ContractAssert.None(wrong);
    }
}
