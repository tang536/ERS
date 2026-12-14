using ERental.DTOs;
using ERental.Models;
using ERental.Services;
using ERental.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace ERental.Controllers;

[ApiController]
[Route("api/ai-image")]
[Authorize(Policy = Policies.AdminOnly)]
public class AiImageController(AiImageService svc, AiProgressTracker tracker, ILogger<AiImageController> logger) : ControllerBase
{
    private readonly AiImageService _svc = svc;
    private readonly AiProgressTracker _tracker = tracker;
    private readonly ILogger<AiImageController> _logger = logger;

    [HttpGet("status")]
    public async Task<IActionResult> GetAiServiceStatus(CancellationToken ct)
    {
        var status = await _svc.GetStatusAsync(ct);
        return Ok(new ApiResponse<AiImageStatus> { Data = status });
    }

    [HttpGet("templates")]
    [ProducesResponseType(typeof(ApiResponse<List<string>>), StatusCodes.Status200OK)]
    public IActionResult ListAiTemplates()
    {
        return Ok(new ApiResponse<List<string>> { Data = _svc.ListTemplates() });
    }

    [HttpGet("schema")]
    public async Task<IActionResult> GetWorkflowSchema([FromQuery] string template, CancellationToken ct)
    {
        try
        {
            var schema = await _svc.BuildSchemaAsync(template, ct);
            return Ok(new ApiResponse<AiTemplateSchema> { Data = schema });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI schema 生成失败：{Template}", template);
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }

    [HttpGet("progress/{jobId}")]
    [ProducesResponseType(typeof(ApiResponse<AiProgressState?>), StatusCodes.Status200OK)]
    public IActionResult GetAiJobProgress(string jobId)
    {
        var state = _tracker.Get(jobId);
        return Ok(new ApiResponse<AiProgressState?> { Data = state });
    }

    [HttpPost("text2img")]
    public async Task<IActionResult> GenerateImageByText([FromBody] AiImageRequest req, CancellationToken ct)
    {
        try
        {
            var result = await _svc.GenerateAsync(req, null, null, ct);
            return Ok(new ApiResponse<AiImageResult> { Data = result, Message = "生成成功" });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI 文生图失败：模板 {Template}", req.Template);
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }

    [HttpPost("img2img")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 6 * 1024 * 1024)]
    public async Task<IActionResult> GenerateImageByImage([FromForm] AiImageRequest req, IFormFile? file, [FromForm] string? inputsJson, CancellationToken ct)
    {
        try
        {
            if (file == null || file.Length == 0) throw new BusinessException("图生图需要上传参考图");
            if (!string.IsNullOrWhiteSpace(inputsJson)) req.Inputs = JsonSerializer.Deserialize<Dictionary<string, object?>>(inputsJson);
            await using var stream = file.OpenReadStream();
            var result = await _svc.GenerateAsync(req, stream, file.FileName, ct);
            return Ok(new ApiResponse<AiImageResult> { Data = result, Message = "生成成功" });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI 图生图失败：模板 {Template}", req.Template);
            return BadRequest(new ApiResponse<object> { Code = 400, Message = ErrorText.Safe(ex), Success = false });
        }
    }
}
