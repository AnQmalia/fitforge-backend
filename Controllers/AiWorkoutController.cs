using Microsoft.AspNetCore.Mvc;
using FitForge.Api.DTOs;
using FitForge.Api.Services;

namespace FitForge.Api.Controllers;

[Route("api/[controller]")]
[ApiController]
public class AiWorkoutController : ControllerBase
{
    private readonly GeminiService _geminiService;
    private readonly OpenAiService _openAiService;
    private readonly IConfiguration _configuration;

    public AiWorkoutController(
        GeminiService geminiService,
        OpenAiService openAiService,
        IConfiguration configuration)
    {
        _geminiService = geminiService;
        _openAiService = openAiService;
        _configuration = configuration;
    }

    [HttpPost("generate")]
    public async Task<IActionResult> GeneratePlan([FromBody] AiPromptDto dto)
    {
        var goal = dto.FitnessGoal.Trim();
        var level = dto.ExperienceLevel.Trim();
        var equipment = dto.EquipmentAvailable.Trim();

        if (string.IsNullOrWhiteSpace(goal) ||
            string.IsNullOrWhiteSpace(level) ||
            string.IsNullOrWhiteSpace(equipment))
        {
            return BadRequest(new { Message = "Uzupełnij cel, poziom doświadczenia i dostępny sprzęt." });
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(_configuration["Gemini:ApiKey"]))
            {
                var generatedPlan = await _geminiService.GenerateWorkoutPlanTextAsync(
                    goal,
                    level,
                    equipment);

                return Ok(new
                {
                    Message = "Git",
                    PlanContent = generatedPlan,
                    Source = "gemini"
                });
            }

            if (!string.IsNullOrWhiteSpace(_configuration["OpenAi:ApiKey"]))
            {
                var generatedPlan = await _openAiService.GenerateWorkoutPlanTextAsync(
                    goal,
                    level,
                    equipment);

                return Ok(new
                {
                    Message = "Git",
                    PlanContent = generatedPlan,
                    Source = "openai"
                });
            }

            return StatusCode(503, new
            {
                Message = "Brak skonfigurowanego klucza API (Gemini:ApiKey)."
            });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { Message = "Error", Error = ex.Message });
        }
    }
}
