using ResolveIT.Api.Services;
using ResolveIT.Domain.Entities;
using ResolveIT.Domain.Enums;
using ResolveIT.Infrastructure.Demo;
using ResolveIT.Infrastructure.Knowledge;
using ResolveIT.Infrastructure.Protection;

namespace ResolveIT.IntegrationTests;

public sealed class AiTextTests
{
    private static readonly TextRedactor Redactor = new(new RedactionOptions(), ["Maria Lopez"]);

    [Theory]
    [InlineData("password is Winter2026! ok", "Winter2026", "password")]
    [InlineData("PWD=\"two words\"", "two words", "password")]
    [InlineData("Server=db;Password=abc;Encrypt=True", "abc", "password")]
    [InlineData("password was changed to Summer-77", "Summer-77", "password")]
    [InlineData("user admin pass Winter12 works", "Winter12", "password")]
    [InlineData("Temp password -> Abc!2345", "Abc!2345", "password")]
    [InlineData("password for the vpn is Zebra99!", "Zebra99!", "password")]
    [InlineData("log in with admin/Passw0rd1", "Passw0rd1", "password")]
    [InlineData("curl -u bob:S3cr3tPw https://x", "S3cr3tPw", "password")]
    [InlineData("{\"password\":\"json-Secret1\"}", "json-Secret1", "password")]
    [InlineData("DB_PASSWORD=envSecret1", "envSecret1", "password")]
    [InlineData("api key abcd1234efgh", "abcd1234efgh", "password")]
    [InlineData("phone 9876543210", "9876543210", "phone")]
    [InlineData("The PIN for the door has been set to 4417 today", "4417", "password")]
    [InlineData("Password reset to: Autumn_8x", "Autumn_8x", "password")]
    [InlineData("p\u200bassword: hunter2", "hunter2", "password")]
    [InlineData("postgres://app:s3cret@db/x", "s3cret", "connection secret")]
    [InlineData("client_secret = abc-def-ghi", "abc-def-ghi", "access key")]
    [InlineData("AccountKey=Zm9vYmFy;x", "Zm9vYmFy", "access key")]
    [InlineData("https://x.blob/f?sv=1&sig=abcDEF123", "abcDEF123", "access key")]
    [InlineData("Authorization: Bearer abcdefghijklmnop1234", "abcdefghijklmnop1234", "access token")]
    [InlineData("key AKIAABCDEFGHIJKLMNOP", "AKIAABCDEFGHIJKLMNOP", "access token")]
    [InlineData("use eyJhbGciOi.eyJzdWIi.c2ln now", "eyJzdWIi", "access token")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nMIIabc\n-----END RSA PRIVATE KEY-----", "MIIabc", "private key")]
    [InlineData("try aB3dE5fG7hJ9kL1mN3pQ5r", "aB3dE5fG7hJ9kL1mN3pQ5r", "possible secret")]
    [InlineData("card 4111 1111 1111 1111", "1111", "card number")]
    [InlineData("PAN ABCDE1234F", "ABCDE1234F", "identity number")]
    [InlineData("call +91 98765 43210", "43210", "phone")]
    [InlineData("mail jo.doe@example.co.in", "jo.doe", "email")]
    [InlineData("ask maria lopez about it", "lopez", "name")]
    public void Redactor_removes_secrets_and_reports_their_type(string text, string secret, string type)
    {
        var result = Redactor.Redact(text);
        Assert.True(result.IsTrusted, result.Problem);
        Assert.DoesNotContain(secret, result.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(type, result.Removed.Keys);
    }

    [Theory]
    [InlineData("INC-1001 failed with 0x80070005 on 10.20.30.40 at 2026-12-26 10:06:28")]
    [InlineData("To reset your password, open the portal")]
    [InlineData("KB5034441 version 10.0.19045.3930, port 5156")]
    [InlineData("System.Data.SqlClient.SqlException at Contoso.Orders.Mapper.ToEntity in job 6f1d8f0e-52a5-4b0c-9a55-3b1f2f6f6c11")]
    public void Redactor_keeps_technical_text(string text)
    {
        var result = Redactor.Redact(text, strict: true);
        Assert.Equal((text, true), (result.Text, result.IsTrusted));
        Assert.Empty(result.Removed);
    }

    [Theory]
    [InlineData("The login for the old server: try Blue$Horse77")]
    [InlineData("credentials are in the safe, try Tr0ub4dor")]
    public void Work_note_with_an_unclear_credential_is_withheld(string text)
    {
        var result = Redactor.Redact(text, strict: true);
        Assert.False(result.IsTrusted);
        Assert.Empty(result.Text);
    }

    [Fact]
    public void Text_that_cannot_be_checked_is_withheld()
    {
        Assert.False(Redactor.Redact(new string('a', 50_001)).IsTrusted);
        // A custom pattern that is too slow for this text must withhold it, not let it pass.
        var slow = new TextRedactor(new RedactionOptions { CustomPatterns = [new() { Name = "slow", Pattern = @"(a+)+\d" }] }, []);
        var result = slow.Redact(new string('a', 40));
        Assert.Equal((false, ""), (result.IsTrusted, result.Text));
    }

    [Fact]
    public void Company_patterns_are_applied_and_checked_at_start()
    {
        var options = new RedactionOptions { CustomPatterns = [new() { Name = "project", Pattern = "Falcon" }] };
        Assert.True(options.IsValid());
        var redactor = new TextRedactor(options, []);
        Assert.Equal("[project removed] is down", redactor.Redact("Falcon is down").Text);
        Assert.NotEqual(Redactor.PolicyVersion, redactor.PolicyVersion);
        Assert.False(new RedactionOptions { CustomPatterns = [new() { Name = "bad", Pattern = "(" }] }.IsValid());
        Assert.False(new RedactionOptions { CustomPatterns = [new() { Name = "matches nothing", Pattern = "x*" }] }.IsValid());
    }

    [Fact]
    public void Similar_search_text_has_technical_facts_and_no_secrets()
    {
        var incident = new Incident { Title = "Portal down", Application = "Portal", Category = "Application", ErrorMessage = "HTTP 500 - NullReferenceException",
            Description = "Password: hunter2 was used. " + new string('x', 3000) };
        var query = SimilarIncidentService.BuildQuery(incident, Redactor);
        Assert.Contains("Technical terms: HTTP 500, NullReferenceException", query);
        Assert.DoesNotContain("hunter2", query);
        Assert.InRange(query.Length, 1, 1800);
    }

    [Theory]
    [InlineData(false, "ResolveIT_Dev", "ResolveIT_Dev")]
    [InlineData(true, "ResolveIT_Dev", "Other")]
    [InlineData(true, "ResolveIT_Dev", null)]
    [InlineData(true, "ResolveIT_Production", "ResolveIT_Production")]
    [InlineData(true, null, null)]
    public void Demo_data_is_refused_outside_a_confirmed_development_database(bool development, string? database, string? confirmed) =>
        Assert.NotNull(DemoDataSeeder.GetRefusal(development, database, confirmed));

    [Fact]
    public void Demo_data_is_allowed_in_a_confirmed_development_database() =>
        Assert.Null(DemoDataSeeder.GetRefusal(true, "ResolveIT_Dev", "resolveit_dev"));

    [Fact]
    public void Long_text_is_split_without_losing_words()
    {
        var text = string.Join(' ', Enumerable.Range(0, 2000)) + new string('x', 5000);
        var parts = AiRecordRules.Split(text).ToList();
        Assert.All(parts, part => Assert.InRange(part.Length, 1, 1800));
        Assert.Equal(text.Replace(" ", ""), string.Concat(parts).Replace(" ", ""));
    }
}
