using AquaContour.Api.Contracts;
using AquaContour.Api.Infrastructure;
using AquaContour.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaContour.Api.Controllers;

/// <summary>API IoT-клієнта; замість токена - ключ пристрою в заголовку.</summary>
[ApiController, Route("api/v1/device"), AllowAnonymous]
public class DeviceController(DeviceService devices, FirmwareService firmware) : ControllerBase
{
    [HttpGet("commands")]
    public async Task<List<CommandResponse>> TakeCommands(
        [FromHeader(Name = DeviceKey.Header)] string? key)
    {
        var controller = await devices.AuthenticateAsync(key);
        return await devices.TakeCommandsAsync(controller);
    }

    [HttpPost("commands/{id:guid}/result")]
    public async Task<CommandResponse> Complete(
        [FromHeader(Name = DeviceKey.Header)] string? key,
        Guid id,
        CommandResultRequest request)
    {
        var controller = await devices.AuthenticateAsync(key);
        return await devices.CompleteCommandAsync(controller, id, request);
    }

    [HttpPost("telemetry")]
    public async Task<TelemetryBatchResponse> Telemetry(
        [FromHeader(Name = DeviceKey.Header)] string? key, TelemetryBatchRequest request)
    {
        var controller = await devices.AuthenticateAsync(key);
        return await devices.SaveTelemetryAsync(controller, request);
    }

    /// <summary>Поточні налаштування контуру та пропозиція оновлення мікропрограми.</summary>
    [HttpGet("config")]
    public async Task<DeviceConfigResponse> Config(
        [FromHeader(Name = DeviceKey.Header)] string? key, [FromQuery] string? firmwareVersion)
    {
        var controller = await devices.AuthenticateAsync(key);
        return await firmware.BuildConfigAsync(controller, firmwareVersion);
    }

    /// <summary>Образ мікропрограми заданої версії.</summary>
    [HttpGet("firmware/{version}")]
    public async Task<FileContentResult> Firmware(
        [FromHeader(Name = DeviceKey.Header)] string? key, string version)
    {
        var controller = await devices.AuthenticateAsync(key);
        return File(await firmware.DownloadAsync(controller, version),
            "application/octet-stream");
    }
}
