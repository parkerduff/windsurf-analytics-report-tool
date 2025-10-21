using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;

class Program
{
    static async Task Main(string[] args)
    {
        Console.WriteLine("Windsurf User Page Analytics API Caller\n");
        
        // Load configuration
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
            .Build();

        string serviceKey = configuration["Windsurf:ServiceKey"] ?? "";
        
        if (string.IsNullOrEmpty(serviceKey) || serviceKey == "your_service_key_here")
        {
            Console.WriteLine("ERROR: Please configure your service key in appsettings.json");
            Console.WriteLine("Get your service key from: https://windsurf.com/team/settings");
            return;
        }

        try
        {
            // Set date range
            string startDate = "2025-01-01T00:00:00Z";
            string endDate = "2025-12-31T23:59:59Z";
            
            Console.WriteLine($"Fetching user emails from {startDate} to {endDate}...\n");
            
            // Get all user emails
            List<string> emails = await GetUserEmailsAsync(serviceKey, startDate, endDate);
            
            // Remove duplicates
            var uniqueEmails = emails.Distinct().ToList();
            
            Console.WriteLine($"Found {uniqueEmails.Count} unique users (from {emails.Count} total records)\n");
            
            if (uniqueEmails.Count == 0)
            {
                Console.WriteLine("No users found for the specified date range.");
                return;
            }

            // Get prompts used for all users in parallel
            Console.WriteLine("Fetching prompts used for all users in parallel...\n");
            
            var promptsByEmail = await GetPromptsUsedByEmailAsync(serviceKey, uniqueEmails.ToArray(), startDate, endDate);
            
            // Sort by largest to smallest and display
            Console.WriteLine("Prompts Used by Email (Sorted by Usage):");
            Console.WriteLine("=========================================");
            
            foreach (var kvp in promptsByEmail.OrderByDescending(x => x.Value))
            {
                Console.WriteLine($"  {kvp.Key,-40} {kvp.Value,10:F2} credits");
            }
            
            // Show summary statistics
            double grandTotal = promptsByEmail.Values.Sum();
            double average = promptsByEmail.Values.Average();
            
            Console.WriteLine("\nSummary:");
            Console.WriteLine("========");
            Console.WriteLine($"  Total Credits:   {grandTotal,10:F2}");
            Console.WriteLine($"  Average/User:    {average,10:F2}");
            Console.WriteLine($"  Total Users:     {promptsByEmail.Count,10}");
        }
        catch (Exception e)
        {
            Console.WriteLine($"\nException Caught: {e.Message}");
        }
    }

    /// <summary>
    /// Calls the Windsurf User Page Analytics API and returns a list of user emails
    /// </summary>
    /// <param name="serviceKey">Service key with "Teams Read-only" permissions</param>
    /// <param name="startTimestamp">Start time in RFC 3339 format (e.g., "2025-01-01T00:00:00Z")</param>
    /// <param name="endTimestamp">End time in RFC 3339 format (e.g., "2025-12-31T23:59:59Z")</param>
    /// <returns>List of email addresses</returns>
    public static async Task<List<string>> GetUserEmailsAsync(string serviceKey, string startTimestamp, string endTimestamp)
    {
        using HttpClient client = new HttpClient();
        
        // Prepare request payload
        var requestPayload = new UserPageAnalyticsRequest
        {
            ServiceKey = serviceKey,
            StartTimestamp = startTimestamp,
            EndTimestamp = endTimestamp
        };

        string jsonPayload = JsonSerializer.Serialize(requestPayload, new JsonSerializerOptions 
        { 
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase 
        });

        var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

        // Make POST request to Windsurf API
        string apiUrl = "https://server.codeium.com/api/v1/UserPageAnalytics";
        HttpResponseMessage response = await client.PostAsync(apiUrl, content);

        // Ensure success status code
        response.EnsureSuccessStatusCode();

        // Parse response
        string responseBody = await response.Content.ReadAsStringAsync();
        var analyticsResponse = JsonSerializer.Deserialize<UserPageAnalyticsResponse>(responseBody, new JsonSerializerOptions 
        { 
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase 
        });

        // Extract emails from the response
        List<string> emails = new List<string>();
        if (analyticsResponse?.UserTableStats != null)
        {
            foreach (var user in analyticsResponse.UserTableStats)
            {
                if (!string.IsNullOrEmpty(user.Email))
                {
                    emails.Add(user.Email);
                }
            }
        }

        return emails;
    }

    /// <summary>
    /// Gets the total prompts used for a specific user within a date range
    /// </summary>
    /// <param name="serviceKey">Service key with "Teams Read-only" permissions</param>
    /// <param name="email">User's email address</param>
    /// <param name="startTimestamp">Start time in RFC 3339 format (e.g., "2025-01-01T00:00:00Z")</param>
    /// <param name="endTimestamp">End time in RFC 3339 format (e.g., "2025-12-31T23:59:59Z")</param>
    /// <returns>Total prompts used (divided by 100 for human-readable value)</returns>
    public static async Task<double> GetTotalPromptsUsedAsync(string serviceKey, string email, string startTimestamp, string endTimestamp)
    {
        using HttpClient client = new HttpClient();
        
        // Prepare request payload
        var requestPayload = new CascadeAnalyticsRequest
        {
            ServiceKey = serviceKey,
            Emails = new List<string> { email },
            StartTimestamp = startTimestamp,
            EndTimestamp = endTimestamp,
            QueryRequests = new List<QueryRequest>
            {
                new QueryRequest { CascadeRuns = new CascadeRunsQuery() }
            }
        };

        string jsonPayload = JsonSerializer.Serialize(requestPayload, new JsonSerializerOptions 
        { 
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });

        var content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");

        // Make POST request to Windsurf Cascade Analytics API
        string apiUrl = "https://server.codeium.com/api/v1/CascadeAnalytics";
        HttpResponseMessage response = await client.PostAsync(apiUrl, content);

        // Ensure success status code
        response.EnsureSuccessStatusCode();

        // Parse response
        string responseBody = await response.Content.ReadAsStringAsync();
        var analyticsResponse = JsonSerializer.Deserialize<CascadeAnalyticsResponse>(responseBody, new JsonSerializerOptions 
        { 
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase 
        });

        // Sum all promptsUsed from cascade runs
        double totalPromptsUsed = 0;
        
        if (analyticsResponse?.QueryResults != null && analyticsResponse.QueryResults.Count > 0)
        {
            var firstResult = analyticsResponse.QueryResults[0];
            if (firstResult.CascadeRuns?.CascadeRuns != null)
            {
                foreach (var run in firstResult.CascadeRuns.CascadeRuns)
                {
                    if (!string.IsNullOrEmpty(run.PromptsUsed) && double.TryParse(run.PromptsUsed, out double promptValue))
                    {
                        totalPromptsUsed += promptValue;
                    }
                }
            }
        }

        return totalPromptsUsed / 100.0;
    }

    /// <summary>
    /// Gets the total prompts used for multiple users in parallel
    /// </summary>
    /// <param name="serviceKey">Service key with "Teams Read-only" permissions</param>
    /// <param name="emails">Array of user email addresses</param>
    /// <param name="startTimestamp">Start time in RFC 3339 format (e.g., "2025-01-01T00:00:00Z")</param>
    /// <param name="endTimestamp">End time in RFC 3339 format (e.g., "2025-12-31T23:59:59Z")</param>
    /// <returns>Dictionary mapping email addresses to their total prompts used</returns>
    public static async Task<Dictionary<string, double>> GetPromptsUsedByEmailAsync(string serviceKey, string[] emails, string startTimestamp, string endTimestamp)
    {
        // Create parallel tasks for each email using tuples for cleaner code
        var tasks = emails.Select(async email => 
            (email, promptsUsed: await GetTotalPromptsUsedAsync(serviceKey, email, startTimestamp, endTimestamp))
        ).ToArray();

        // Wait for all tasks to complete
        var results = await Task.WhenAll(tasks);

        // Convert to dictionary using LINQ
        return results.ToDictionary(r => r.email, r => r.promptsUsed);
    }
}

// Request model
public class UserPageAnalyticsRequest
{
    [JsonPropertyName("service_key")]
    public string ServiceKey { get; set; } = "";

    [JsonPropertyName("start_timestamp")]
    public string StartTimestamp { get; set; } = "";

    [JsonPropertyName("end_timestamp")]
    public string EndTimestamp { get; set; } = "";

    [JsonPropertyName("group_name")]
    public string? GroupName { get; set; }
}

// Response models
public class UserPageAnalyticsResponse
{
    [JsonPropertyName("userTableStats")]
    public List<UserStatistics>? UserTableStats { get; set; }
}

public class UserStatistics
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("lastUpdateTime")]
    public string? LastUpdateTime { get; set; }

    [JsonPropertyName("apiKey")]
    public string? ApiKey { get; set; }

    [JsonPropertyName("activeDays")]
    public int ActiveDays { get; set; }

    [JsonPropertyName("disableCodeium")]
    public bool? DisableCodeium { get; set; }

    [JsonPropertyName("lastAutocompleteUsageTime")]
    public string? LastAutocompleteUsageTime { get; set; }

    [JsonPropertyName("lastChatUsageTime")]
    public string? LastChatUsageTime { get; set; }

    [JsonPropertyName("lastCommandUsageTime")]
    public string? LastCommandUsageTime { get; set; }
}

// Cascade Analytics Request Models
public class CascadeAnalyticsRequest
{
    [JsonPropertyName("service_key")]
    public string ServiceKey { get; set; } = "";

    [JsonPropertyName("emails")]
    public List<string>? Emails { get; set; }

    [JsonPropertyName("group_name")]
    public string? GroupName { get; set; }

    [JsonPropertyName("start_timestamp")]
    public string StartTimestamp { get; set; } = "";

    [JsonPropertyName("end_timestamp")]
    public string EndTimestamp { get; set; } = "";

    [JsonPropertyName("ide_types")]
    public List<string>? IdeTypes { get; set; }

    [JsonPropertyName("query_requests")]
    public List<QueryRequest> QueryRequests { get; set; } = new();
}

public class QueryRequest
{
    [JsonPropertyName("cascade_runs")]
    public CascadeRunsQuery? CascadeRuns { get; set; }

    [JsonPropertyName("cascade_lines")]
    public CascadeLinesQuery? CascadeLines { get; set; }

    [JsonPropertyName("cascade_tool_usage")]
    public CascadeToolUsageQuery? CascadeToolUsage { get; set; }
}

public class CascadeRunsQuery
{
    // Empty object as per API spec
}

public class CascadeLinesQuery
{
    // Empty object as per API spec
}

public class CascadeToolUsageQuery
{
    // Empty object as per API spec
}

// Cascade Analytics Response Models
public class CascadeAnalyticsResponse
{
    [JsonPropertyName("queryResults")]
    public List<QueryResult>? QueryResults { get; set; }
}

public class QueryResult
{
    [JsonPropertyName("cascadeRuns")]
    public CascadeRunsResult? CascadeRuns { get; set; }

    [JsonPropertyName("cascadeLines")]
    public CascadeLinesResult? CascadeLines { get; set; }

    [JsonPropertyName("cascadeToolUsage")]
    public CascadeToolUsageResult? CascadeToolUsage { get; set; }
}

public class CascadeRunsResult
{
    [JsonPropertyName("cascadeRuns")]
    public List<CascadeRun>? CascadeRuns { get; set; }
}

public class CascadeRun
{
    [JsonPropertyName("day")]
    public string? Day { get; set; }

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("mode")]
    public string? Mode { get; set; }

    [JsonPropertyName("messagesSent")]
    public string? MessagesSent { get; set; }

    [JsonPropertyName("cascadeId")]
    public string? CascadeId { get; set; }

    [JsonPropertyName("promptsUsed")]
    public string? PromptsUsed { get; set; }
}

public class CascadeLinesResult
{
    [JsonPropertyName("cascadeLines")]
    public List<CascadeLine>? CascadeLines { get; set; }
}

public class CascadeLine
{
    [JsonPropertyName("day")]
    public string? Day { get; set; }

    [JsonPropertyName("linesSuggested")]
    public string? LinesSuggested { get; set; }

    [JsonPropertyName("linesAccepted")]
    public string? LinesAccepted { get; set; }
}

public class CascadeToolUsageResult
{
    [JsonPropertyName("cascadeToolUsage")]
    public List<CascadeToolUsage>? CascadeToolUsage { get; set; }
}

public class CascadeToolUsage
{
    [JsonPropertyName("tool")]
    public string? Tool { get; set; }

    [JsonPropertyName("count")]
    public string? Count { get; set; }
}
