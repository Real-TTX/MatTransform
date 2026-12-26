using MatTransform.Infrastructure.Accounts;
using MatTransform.Web.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using QRCoder;

namespace MatTransform.Web.Pages.Account;

/// <summary>Turns the second factor on and off and makes recovery codes.</summary>
[SignedIn]
public sealed class TwoFactorModel(TwoFactorService twoFactor) : PersonPage
{
    private const string CodesKey = "RecoveryCodes";
    private const int Few = 3;

    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    public TwoFactorView State { get; private set; } = new(false, 0, false);

    /// <summary>The key that waits for its first code.</summary>
    public TwoFactorSetup? Setup { get; private set; }

    /// <summary>New recovery codes. They are shown this once.</summary>
    public string[]? Codes { get; private set; }

    public bool FewCodes => State.CodesLeft <= Few;

    /// <summary>In groups of four, for typing it.</summary>
    public string SpacedKey => string.Join(' ', Setup!.Key.Chunk(4).Select(part => new string(part)));

    public string Picture
    {
        get
        {
            using var code = QRCodeGenerator.GenerateQrCode(Setup!.Address, QRCodeGenerator.ECCLevel.M);
            using var picture = new PngByteQRCode(code);
            return "data:image/png;base64," + Convert.ToBase64String(picture.GetGraphic(6));
        }
    }

    public async Task OnGetAsync(bool setup)
    {
        Codes = TempData[CodesKey] as string[];
        await LoadAsync(setup);
    }

    public async Task<IActionResult> OnPostBeginAsync()
    {
        if (await TryAsync(() => twoFactor.BeginAsync(Session, Password, Ct)))
        {
            return Redirect("/account/two-factor?setup=true");
        }

        await LoadAsync(false);
        return Page();
    }

    public async Task<IActionResult> OnPostFinishAsync()
    {
        if (await TryAsync(async () => Keep(await twoFactor.FinishAsync(Session, Code, Ct))))
        {
            Flash(T("TwoFactor.IsOn"));
            return Redirect("/account/two-factor");
        }

        await LoadAsync(true);
        return Page();
    }

    public async Task<IActionResult> OnPostNewCodesAsync()
    {
        if (await TryAsync(async () => Keep(await twoFactor.RenewCodesAsync(Session, Password, Ct))))
        {
            return Redirect("/account/two-factor");
        }

        await LoadAsync(false);
        return Page();
    }

    public async Task<IActionResult> OnPostTurnOffAsync()
    {
        if (await TryAsync(() => twoFactor.TurnOffAsync(Session, Password, Ct)))
        {
            Flash(T("TwoFactor.IsOff"));
            return Redirect("/account/two-factor");
        }

        await LoadAsync(false);
        return Page();
    }

    private void Keep(IReadOnlyList<string> codes) => TempData[CodesKey] = codes.ToArray();

    private async Task LoadAsync(bool setup)
    {
        State = await twoFactor.GetAsync(Session, Ct);
        Setup = setup ? await twoFactor.SetupAsync(Session, Ct) : null;
    }
}
