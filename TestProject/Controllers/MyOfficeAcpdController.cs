using AccountApi.Models.Requests;
using AccountApi.Services;
using Microsoft.AspNetCore.Mvc;
using TestProject.Model.Response;
using static TestProject.Model.Common.DataHelper;

namespace AccountApi.Controllers;

[ApiController]
[Route("api/myofficeacpd")]
public class MyOfficeAcpdController : ControllerBase
{
    private readonly IMyOfficeAcpdService _service;

    public MyOfficeAcpdController(IMyOfficeAcpdService service)
    {
        _service = service;
    }

    [HttpPost]
    public async Task<IActionResult> Create(
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        [FromBody] AccountSaveRequest? request)
    {
        if (!ModelState.IsValid)
        {
            AccountResponse err = new AccountResponse();
            err.SetResponseCode(ReturnCode.BadRequest, "無效的 JSON 請求格式。");
            return StatusCode(StatusCodes.Status400BadRequest, err);
        }

        var (statusCode, response) = await _service.CreateAsync(idempotencyKey, request);

        if (statusCode == StatusCodes.Status201Created && response.Data is not null)
        {
            return CreatedAtAction(nameof(GetById), new { id = response.Data.Id }, response);
        }

        return StatusCode(statusCode, response);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(string id)
    {
        var (statusCode, response) = await _service.GetByIdAsync(id);
        return StatusCode(statusCode, response);
    }

    [HttpGet]
    public async Task<IActionResult> GetList([FromQuery] string? name, [FromQuery] string? email)
    {
        var (statusCode, response) = await _service.GetListAsync(name, email);
        return StatusCode(statusCode, response);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(string id, [FromBody] AccountSaveRequest? request)
    {
        if (!ModelState.IsValid)
        {
            var err = new AccountResponse();
            err.SetResponseCode(ReturnCode.BadRequest, "無效的 JSON 請求格式。");
            return StatusCode(StatusCodes.Status400BadRequest, err);
        }

        var (statusCode, response) = await _service.UpdateAsync(id, request);
        return StatusCode(statusCode, response);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(string id)
    {
        var (statusCode, response) = await _service.DeleteAsync(id);

        if (statusCode == StatusCodes.Status204NoContent)
        {
            return NoContent();
        }

        return StatusCode(statusCode, response);
    }
}