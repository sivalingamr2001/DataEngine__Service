using DataEngine.API.Interfaces;
using DataEngine.Core.Domain;
using DataEngine.Core.Enums;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace DataEngine.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class DynProcessController : ControllerBase
    {
        private readonly ILogger<DynProcessController> _logger;
        private readonly IDynProcessRepository _dynProcessRepository;

        public DynProcessController(
            ILogger<DynProcessController> logger,
            IDynProcessRepository dynProcessRepository)
        {
            _logger = logger;
            _dynProcessRepository = dynProcessRepository;
        }

        [HttpGet("ExecuteQuery")]
        public async Task<IActionResult> ExecuteQueryGet(
            [FromQuery] int queryNumber = 0,
            [FromQuery] string? inputParameters = null,
            [FromQuery] int? count = 1,
            [FromQuery] int? pageNumber = 1,
            [FromQuery] bool includeReferenceLabels = false,
            [FromQuery] bool enableServerSideSorting = false,
            [FromQuery] string? sortField = null,
            [FromQuery] string sortDirection = "asc",
            [FromQuery] bool enableServerSideFiltering = false,
            [FromQuery] string? filterConditions = null,
            [FromQuery] string? fetchTimezone = null,
            [FromQuery] string? searchText = null)
        {
            try
            {
                if (queryNumber <= 0)
                {
                    return BadRequest("queryNumber parameter is required.");
                }

                var config = new FetchConfig
                {
                    QueryNumber = queryNumber,
                    InputParameters = ParseJsonDocument(inputParameters),
                    Count = count ?? 1,
                    PageNumber = pageNumber ?? 1,
                    IncludeReferenceLabels = includeReferenceLabels,
                    EnableServerSideSorting = enableServerSideSorting,
                    SortField = sortField,
                    SortDirection = ParseSortDirection(sortDirection),
                    EnableServerSideFiltering = enableServerSideFiltering,
                    FilterConditions = ParseFilterConditions(filterConditions),
                    FetchTimezone = fetchTimezone,
                    SearchText = searchText,
                    EnableDirectQueryExecution = false
                };

                var result = await _dynProcessRepository.ExecuteQueryAsync(config);
                return Ok(result?.Data ?? Array.Empty<Dictionary<string, object?>>());
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Invalid JSON in inputParameters");
                return BadRequest("Invalid JSON in inputParameters parameter.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error executing query");
                return StatusCode(500, ex.Message);
            }
        }

        [HttpPost("ExecuteQuery")]
        public async Task<IActionResult> ExecuteQueryPost([FromBody] FetchConfig config)
        {
            try
            {
                if (config == null || config.QueryNumber <= 0)
                {
                    return BadRequest("queryNumber parameter is required.");
                }

                var result = await _dynProcessRepository.ExecuteQueryAsync(config);
                return Ok(result?.Data ?? Array.Empty<Dictionary<string, object?>>());
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Invalid JSON in request payload");
                return BadRequest("Invalid JSON in request payload.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error executing query");
                return StatusCode(500, ex.Message);
            }
        }

        [HttpGet("ExecuteQueryWithCount")]
        public async Task<IActionResult> ExecuteQueryWithCountGet(
            [FromQuery] int queryNumber = 0,
            [FromQuery] string? inputParameters = null,
            [FromQuery] int? count = 1,
            [FromQuery] int? pageNumber = 1,
            [FromQuery] bool includeReferenceLabels = false,
            [FromQuery] bool enableServerSideSorting = false,
            [FromQuery] string? sortField = null,
            [FromQuery] string sortDirection = "asc",
            [FromQuery] bool enableServerSideFiltering = false,
            [FromQuery] string? filterConditions = null,
            [FromQuery] string? fetchTimezone = null,
            [FromQuery] string? searchText = null)
        {
            try
            {
                if (queryNumber <= 0)
                {
                    return BadRequest("queryNumber parameter is required.");
                }

                var config = new FetchConfig
                {
                    QueryNumber = queryNumber,
                    InputParameters = ParseJsonDocument(inputParameters),
                    Count = count ?? 1,
                    PageNumber = pageNumber ?? 1,
                    IncludeReferenceLabels = includeReferenceLabels,
                    EnableServerSideSorting = enableServerSideSorting,
                    SortField = sortField,
                    SortDirection = ParseSortDirection(sortDirection),
                    EnableServerSideFiltering = enableServerSideFiltering,
                    FilterConditions = ParseFilterConditions(filterConditions),
                    FetchTimezone = fetchTimezone,
                    SearchText = searchText,
                    EnableDirectQueryExecution = false
                };

                var result = await _dynProcessRepository.ExecuteQueryAsync(config);
                return Ok(new
                {
                    data = result?.Data ?? Array.Empty<Dictionary<string, object?>>(),
                    totalRecordCount = result?.TotalCount ?? 0
                });
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Invalid JSON in inputParameters");
                return BadRequest("Invalid JSON in inputParameters parameter.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error executing query with count");
                return StatusCode(500, ex.Message);
            }
        }

        [HttpPost("ExecuteQueryWithCount")]
        public async Task<IActionResult> ExecuteQueryWithCountPost([FromBody] FetchConfig config)
        {
            try
            {
                if (config == null || config.QueryNumber <= 0)
                {
                    return BadRequest("queryNumber parameter is required.");
                }

                var result = await _dynProcessRepository.ExecuteQueryAsync(config);
                return Ok(new
                {
                    data = result?.Data ?? Array.Empty<Dictionary<string, object?>>(),
                    totalRecordCount = result?.TotalCount ?? 0
                });
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Invalid JSON in request payload");
                return BadRequest("Invalid JSON in request payload.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error executing query with count");
                return StatusCode(500, ex.Message);
            }
        }

        [HttpPost("ProcessTransactionAsync")]
        public async Task<IActionResult> ProcessTransactionAsync([FromBody] TransactionRequest request)
        {
            try
            {
                if (request == null)
                {
                    return BadRequest("Request body is required.");
                }

                var result = await _dynProcessRepository.ProcessTransactionAsync(request);
                return Ok(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error processing transaction");
                var errorMessage = $"[{ex.GetType().Name}] {ex.Message}";
                var innerEx = ex.InnerException;
                var depth = 0;

                while (innerEx != null && depth < 5)
                {
                    errorMessage += $" -> InnerException[{depth}]: [{innerEx.GetType().Name}] {innerEx.Message}";
                    innerEx = innerEx.InnerException;
                    depth++;
                }

                return StatusCode(500, new TransactionResult { Success = false, Message = errorMessage });
            }
        }

        private static JsonDocument? ParseJsonDocument(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return JsonDocument.Parse(json);
        }

        private static SortDirection ParseSortDirection(string sortDirection)
        {
            return string.Equals(sortDirection, "desc", StringComparison.OrdinalIgnoreCase)
                ? SortDirection.Desc
                : SortDirection.Asc;
        }

        private static IReadOnlyList<FilterCondition> ParseFilterConditions(string? filterConditions)
        {
            if (string.IsNullOrWhiteSpace(filterConditions))
            {
                return Array.Empty<FilterCondition>();
            }

            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            IReadOnlyList<FilterCondition>? parsed = JsonSerializer.Deserialize<List<FilterCondition>>(filterConditions, options);
            return parsed ?? Array.Empty<FilterCondition>();
        }
    }
}
