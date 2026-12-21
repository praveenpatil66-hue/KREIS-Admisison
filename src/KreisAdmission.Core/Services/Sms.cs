using System.Net.Http.Headers;
using System.Text;
using KreisAdmission.Core.Domain;
using Microsoft.Extensions.Logging;

namespace KreisAdmission.Core.Services;

/// <summary>Sends one SMS. Throws <see cref="SmsException"/> if the provider did not accept it.</summary>
public interface ISmsSender
{
    bool IsLive { get; }
    /// <param name="templateId">The DLT template the message was approved under; the OTP template when not given.</param>
    Task SendAsync(string mobile, string message, CancellationToken ct = default, string? templateId = null);
}

public sealed class SmsException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Settings for KREIS's SMS provider (section "Sms"). Indian providers differ, so the request is
/// described by templates. Placeholders: {mobile} (10 digits), {mobile91} (with 91 in front),
/// {message}, {sender}, {template} (DLT template ID), {apikey}. In the URL they are URL-encoded.
/// </summary>
public sealed class SmsOptions
{
    /// <summary>e.g. https://sms.example.in/api/send?apikey={apikey}&amp;sender={sender}&amp;to={mobile91}&amp;msg={message}&amp;templateid={template}</summary>
    public string? Url { get; set; }
    /// <summary>GET or POST.</summary>
    public string Method { get; set; } = "GET";
    /// <summary>POST body template, e.g. JSON. Not URL-encoded; JSON-escape is applied when ContentType is application/json.</summary>
    public string? Body { get; set; }
    public string ContentType { get; set; } = "application/x-www-form-urlencoded";
    public string? ApiKey { get; set; }
    /// <summary>If set, the API key is sent in this header instead of (or as well as) the URL.</summary>
    public string? ApiKeyHeader { get; set; }
    public string? SenderId { get; set; }
    public string? TemplateId { get; set; }
    /// <summary>If set, the provider's reply must contain this text to count as sent.</summary>
    public string? SuccessContains { get; set; }
    /// <summary>
    /// The OTP message. Must match the DLT-approved template word for word.
    /// Placeholders: {otp}, {student}, {school}.
    /// </summary>
    public string OtpMessage { get; set; } =
        "{otp} is the OTP to confirm class 6 admission of {student} at KREIS school {school}. Valid for 10 minutes. -KREIS";

    /// <summary>Send SMS to parents when a seat is allotted, an admission is confirmed, or a school records that the child did not join.</summary>
    public bool ParentMessages { get; set; } = true;
    /// <summary>Messages sent each time the sender wakes (every 30 seconds).</summary>
    public int BatchSize { get; set; } = 200;
    /// <summary>KREIS helpline number given in the "did not join" message.</summary>
    public string? Helpline { get; set; }

    /// <summary>Placeholders: {student}, {allotment}, {school}, {date} (last day to report).</summary>
    public string AllottedMessage { get; set; } =
        "{student} ({allotment}) is allotted a class 6 seat at KREIS school {school}. Report to the school with documents by {date}. -KREIS";
    public string? AllottedTemplateId { get; set; }
    /// <summary>Placeholders: {student}, {school}, {date} (admission date).</summary>
    public string AdmittedMessage { get; set; } =
        "Class 6 admission of {student} at KREIS school {school} is confirmed on {date}. -KREIS";
    public string? AdmittedTemplateId { get; set; }
    /// <summary>Placeholders: {student}, {school}, {helpline}.</summary>
    public string NotJoinedMessage { get; set; } =
        "KREIS school {school} has recorded that {student} did not take the class 6 seat. If this is wrong, call {helpline} at once. -KREIS";
    public string? NotJoinedTemplateId { get; set; }

    public string? TemplateFor(ParentSmsKind kind) => kind switch
    {
        ParentSmsKind.Allotted => AllottedTemplateId,
        ParentSmsKind.Admitted => AdmittedTemplateId,
        _ => NotJoinedTemplateId,
    };
}

/// <summary>Used when no SMS provider is configured (test computer): writes the SMS to the log.</summary>
public sealed class LogSmsSender(ILogger<LogSmsSender> log) : ISmsSender
{
    public bool IsLive => false;
    public Task SendAsync(string mobile, string message, CancellationToken ct = default, string? templateId = null)
    {
        log.LogWarning("SMS not sent (no SMS provider configured). To {Mobile}: {Message}", mobile, message);
        return Task.CompletedTask;
    }
}

public sealed class HttpSmsSender(HttpClient http, SmsOptions options, ILogger<HttpSmsSender> log) : ISmsSender
{
    public bool IsLive => true;

    public async Task SendAsync(string mobile, string message, CancellationToken ct = default, string? templateId = null)
    {
        string Fill(string template, Func<string, string> escape) => template
            .Replace("{mobile91}", escape("91" + mobile))
            .Replace("{mobile}", escape(mobile))
            .Replace("{message}", escape(message))
            .Replace("{sender}", escape(options.SenderId ?? ""))
            .Replace("{template}", escape(templateId ?? options.TemplateId ?? ""))
            .Replace("{apikey}", escape(options.ApiKey ?? ""));

        var url = Fill(options.Url!, Uri.EscapeDataString);
        using var request = new HttpRequestMessage(options.Method.Equals("POST", StringComparison.OrdinalIgnoreCase) ? HttpMethod.Post : HttpMethod.Get, url);
        if (request.Method == HttpMethod.Post && options.Body is { Length: > 0 } body)
        {
            var json = options.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase);
            Func<string, string> esc = json ? s => System.Text.Json.JsonEncodedText.Encode(s).ToString() : Uri.EscapeDataString;
            request.Content = new StringContent(Fill(body, esc), Encoding.UTF8);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(options.ContentType);
        }
        if (!string.IsNullOrEmpty(options.ApiKeyHeader)) request.Headers.TryAddWithoutValidation(options.ApiKeyHeader, options.ApiKey);

        HttpResponseMessage response;
        string reply;
        try
        {
            response = await http.SendAsync(request, ct);
            reply = await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogError(ex, "SMS provider could not be reached");
            throw new SmsException("The SMS service could not be reached.", ex);
        }
        if (!response.IsSuccessStatusCode || (options.SuccessContains is { Length: > 0 } ok && !reply.Contains(ok, StringComparison.OrdinalIgnoreCase)))
        {
            // The reply can echo the request; log only its start, never the API key.
            log.LogError("SMS provider refused the message: {Status} {Reply}", (int)response.StatusCode, reply.Length > 200 ? reply[..200] : reply);
            throw new SmsException("The SMS service did not accept the message.");
        }
    }
}
