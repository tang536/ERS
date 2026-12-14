using System.Security.Claims;
using ERental.Authorization;
using ERental.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ERental.Controllers;

[ApiController]
[Route("api/files")]
[Authorize(Policy = Policies.AnyAuthenticated)]
public class FileController(AppDbContext db, IWebHostEnvironment env) : ControllerBase
{
    private const string ContractCategory = "contract";
    private const string MaintenanceCategory = "maintenance";
    private const string HandoverCategory = "handover";
    private const string AiCategory = "ai";
    private const string VehicleCategory = "vehicle";
    private const string AvatarCategory = "avatars";
    private const string CouponCategory = "coupon";
    private const string AddonCategory = "addon";

    private static readonly HashSet<string> AllowedCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        ContractCategory, MaintenanceCategory, HandoverCategory, AiCategory,
        VehicleCategory, AvatarCategory, CouponCategory, AddonCategory
    };

    private readonly AppDbContext _db = db;
    private readonly IWebHostEnvironment _env = env;

    private bool IsCustomer => User.IsInRole(RoleNames.Customer);
    private bool IsAdmin => User.IsInRole(RoleNames.Admin);
    private bool IsReception => User.IsInRole(RoleNames.Reception);
    private int CurrentUserId => int.Parse(User.FindFirst(ClaimTypes.NameIdentifier)!.Value);

    [HttpGet("{category}/{**path}")]
    public async Task<IActionResult> GetPrivateFile(string category, string path)
    {
        return await ServeAsync(category, path);
    }

    [HttpGet("~/uploads/{category}/{**path}")]
    public async Task<IActionResult> GetPrivateFileLegacy(string category, string path)
    {
        return await ServeAsync(category, path);
    }

    private async Task<IActionResult> ServeAsync(string category, string path)
    {
        if (!AllowedCategories.Contains(category)) return NotFound();

        var relative = path.Replace('/', Path.DirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains("..", StringComparison.Ordinal))
            return NotFound();

        var root = Path.GetFullPath(Path.Combine(_env.ContentRootPath, "wwwroot", "uploads", category));
        var fullPath = Path.GetFullPath(Path.Combine(root, relative));
        if (!fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return NotFound();
        if (!System.IO.File.Exists(fullPath)) return NotFound();

        if (!await CanReadAsync(category, relative)) return Forbid();

        var contentType = ContentTypeOf(fullPath);
        Response.Headers.CacheControl = "private, max-age=3600";
        return PhysicalFile(fullPath, contentType);
    }

    private async Task<bool> CanReadAsync(string category, string relative)
    {
        if (category is VehicleCategory or AvatarCategory or CouponCategory or AddonCategory) return true;
        if (category is MaintenanceCategory or HandoverCategory) return IsAdmin || IsReception;

        if (category is AiCategory) return IsAdmin;

        if (category is ContractCategory)
        {
            var url = $"/uploads/{category}/{relative.Replace(Path.DirectorySeparatorChar, '/')}";
            var apiUrl = $"/api/files/{category}/{relative.Replace(Path.DirectorySeparatorChar, '/')}";
            var contract = await _db.Contracts.AsNoTracking()
                .Where(c => c.SignatureUrl == url || c.SignatureUrl == apiUrl)
                .Select(c => new { c.CustomerId })
                .FirstOrDefaultAsync();
            if (contract == null) return false;
            if (IsCustomer) return contract.CustomerId == CurrentUserId;
            return IsAdmin || IsReception;
        }

        return false;
    }

    private static string ContentTypeOf(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ => "application/octet-stream",
    };
}
