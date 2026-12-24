namespace Kilian.LabelConnector;

public sealed class ConnectorOptionsTests
{
    private static ConnectorOptions Valid() => new()
    {
        KilianBaseUrl = "https://kilian.example.at",
        TenantId = "11111111-1111-1111-1111-111111111111",
        ClientId = "22222222-2222-2222-2222-222222222222",
        KilianScope = "api://33333333-3333-3333-3333-333333333333/.default",
        CertificateThumbprint = "0123456789ABCDEF0123456789ABCDEF01234567",
        PrinterName = "DYMO LabelWriter 450",
        PrinterId = "44444444-4444-4444-4444-444444444444",
    };

    [Fact]
    public void A_complete_configuration_is_valid()
    {
        var result = new ConnectorOptionsValidator().Validate(null, Valid());

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void A_placeholder_is_refused_and_the_message_names_the_key()
    {
        var options = Valid();
        options.TenantId = "<tenant id>";

        var result = new ConnectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.Contains("Connector:TenantId", StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_client_id_is_refused_and_the_message_names_the_key()
    {
        var options = Valid();
        options.ClientId = "";

        var result = new ConnectorOptionsValidator().Validate(null, options);

        Assert.Contains(result.Failures!, failure => failure.Contains("Connector:ClientId", StringComparison.Ordinal));
    }

    [Fact]
    public void A_thumbprint_must_be_40_hex_digits()
    {
        var options = Valid();
        options.CertificateThumbprint = "not-a-thumbprint";

        var result = new ConnectorOptionsValidator().Validate(null, options);

        Assert.Contains(result.Failures!, failure => failure.Contains("Connector:CertificateThumbprint", StringComparison.Ordinal));
    }

    [Fact]
    public void The_base_url_must_be_https()
    {
        var options = Valid();
        options.KilianBaseUrl = "http://kilian.example.at";

        var result = new ConnectorOptionsValidator().Validate(null, options);

        Assert.Contains(result.Failures!, failure => failure.Contains("Connector:KilianBaseUrl", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unknown_model_is_refused_and_the_message_names_the_key()
    {
        var result = new PrinterProfileValidator().Validate(null, new PrinterProfile { Model = "LW400" });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.Contains("Printer:Model", StringComparison.Ordinal));
    }

    [Fact]
    public void The_TSP143_profile_is_accepted()
    {
        var result = new PrinterProfileValidator().Validate(null, new PrinterProfile { Model = "TSP143" });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void The_LW450_placement_values_are_not_checked_for_the_TSP143()
    {
        var result = new PrinterProfileValidator().Validate(null, new PrinterProfile { Model = "TSP143", Dpi = 203, LabelLines = 0 });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void The_printer_model_defaults_to_LW450()
    {
        Assert.Equal("LW450", new PrinterProfile().Model);
    }

    [Fact]
    public void The_default_printer_profile_is_valid()
    {
        var result = new PrinterProfileValidator().Validate(null, new PrinterProfile());

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void A_missing_printer_id_is_refused_and_the_message_names_the_key()
    {
        var options = Valid();
        options.PrinterId = "";

        var result = new ConnectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.Contains("Connector:PrinterId", StringComparison.Ordinal));
    }

    [Fact]
    public void A_printer_id_that_is_not_a_guid_is_refused_and_the_message_names_the_key()
    {
        var options = Valid();
        options.PrinterId = "<printer id>";

        var result = new ConnectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, failure => failure.Contains("Connector:PrinterId", StringComparison.Ordinal));
    }

    [Fact]
    public void The_certificate_subject_must_name_the_configured_printer()
    {
        var mismatch = ConnectorIdentity.SubjectMismatch("CN=kilian-printer-55555555-5555-5555-5555-555555555555", "44444444-4444-4444-4444-444444444444");

        Assert.NotNull(mismatch);
        Assert.Contains("44444444-4444-4444-4444-444444444444", mismatch, StringComparison.Ordinal);
    }

    [Fact]
    public void A_certificate_subject_for_the_configured_printer_passes()
    {
        var mismatch = ConnectorIdentity.SubjectMismatch("CN=kilian-printer-44444444-4444-4444-4444-444444444444", "44444444-4444-4444-4444-444444444444");

        Assert.Null(mismatch);
    }

    [Fact]
    public void A_certificate_without_the_printer_subject_prefix_is_refused()
    {
        var mismatch = ConnectorIdentity.SubjectMismatch("CN=44444444-4444-4444-4444-444444444444", "44444444-4444-4444-4444-444444444444");

        Assert.NotNull(mismatch);
    }
}
