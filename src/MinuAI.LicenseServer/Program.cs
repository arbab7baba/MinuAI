using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MinuAI.Core.Licensing;

var port = EnvInt("MINUAI_LICENSE_PORT", 20280);
var host = Environment.GetEnvironmentVariable("MINUAI_LICENSE_HOST") is { Length: > 0 } customHost
    ? customHost
    : "0.0.0.0";
var dataDir = Environment.GetEnvironmentVariable("MINUAI_LICENSE_DATA") is { Length: > 0 } custom
    ? custom
    : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MinuAI-LicenseServer");
Directory.CreateDirectory(dataDir);

// The key is looked up next to the executable first: a double-clicked exe and a
// shortcut can both start with a different working directory, which used to leave
// the server without a signing key even though private.pem sat beside it.
var signingPath = Environment.GetEnvironmentVariable("MINUAI_LICENSE_SIGNING_KEY") is { Length: > 0 } keyPath
    ? keyPath
    : new[]
      {
          Path.Combine(AppContext.BaseDirectory, "private.pem"),
          Path.Combine(Directory.GetCurrentDirectory(), "private.pem"),
          Path.Combine(dataDir, "private.pem")
      }.FirstOrDefault(File.Exists)
      ?? Path.Combine(AppContext.BaseDirectory, "private.pem");

ECDsa? signing = null;
if (File.Exists(signingPath))
{
    signing = ECDsa.Create();
    signing.ImportFromPem(File.ReadAllText(signingPath));
}
else
{
    Console.Error.WriteLine("WARNING: no signing key found. Looked in:");
    Console.Error.WriteLine("         " + Path.Combine(AppContext.BaseDirectory, "private.pem"));
    Console.Error.WriteLine("         " + Path.Combine(Directory.GetCurrentDirectory(), "private.pem"));
    Console.Error.WriteLine("         " + Path.Combine(dataDir, "private.pem"));
    Console.Error.WriteLine("         activation will fail until private.pem is placed there");
    Console.Error.WriteLine("         or MINUAI_LICENSE_SIGNING_KEY points at the key.");
}
var publicKey = signing is null
    ? ""
    : Convert.ToBase64String(signing.ExportSubjectPublicKeyInfo());

var adminToken = Environment.GetEnvironmentVariable("MINUAI_LICENSE_ADMIN_TOKEN");
if (string.IsNullOrWhiteSpace(adminToken))
{
    var tokenPath = Path.Combine(dataDir, "admin-token.txt");
    if (File.Exists(tokenPath))
    {
        adminToken = File.ReadAllText(tokenPath).Trim();
    }
    else
    {
        adminToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        File.WriteAllText(tokenPath, adminToken + Environment.NewLine);
    }
}

var store = new LicenseStore(dataDir);

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options => options.SingleLine = true);

// Optional TLS: set MINUAI_LICENSE_TLS_PFX (+ MINUAI_LICENSE_TLS_PASSWORD) or
// MINUAI_LICENSE_TLS_CERT + MINUAI_LICENSE_TLS_KEY to serve licenses over HTTPS.
var tlsPfx = Environment.GetEnvironmentVariable("MINUAI_LICENSE_TLS_PFX") ?? "";
var tlsPfxPassword = Environment.GetEnvironmentVariable("MINUAI_LICENSE_TLS_PASSWORD") ?? "";
var tlsCertPath = Environment.GetEnvironmentVariable("MINUAI_LICENSE_TLS_CERT") ?? "";
var tlsKeyPath = Environment.GetEnvironmentVariable("MINUAI_LICENSE_TLS_KEY") ?? "";
var useTls = false;
System.Security.Cryptography.X509Certificates.X509Certificate2? serverCert = null;
try
{
    if (!string.IsNullOrWhiteSpace(tlsPfx) && File.Exists(tlsPfx))
    {
        serverCert = System.Security.Cryptography.X509Certificates.X509CertificateLoader
            .LoadPkcs12FromFile(tlsPfx, tlsPfxPassword);
        useTls = serverCert is not null;
    }
    else if (!string.IsNullOrWhiteSpace(tlsCertPath) && !string.IsNullOrWhiteSpace(tlsKeyPath)
             && File.Exists(tlsCertPath) && File.Exists(tlsKeyPath))
    {
        using var pem = System.Security.Cryptography.X509Certificates.X509Certificate2
            .CreateFromPemFile(tlsCertPath, tlsKeyPath);
        serverCert = System.Security.Cryptography.X509Certificates.X509CertificateLoader
            .LoadCertificate(pem.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12));
        useTls = serverCert is not null;
    }
}
catch (Exception ex)
{
    Console.Error.WriteLine("WARNING: TLS certificate could not be loaded, falling back to HTTP: " + ex.Message);
    serverCert = null;
    useTls = false;
}

var scheme = useTls ? "https" : "http";
builder.WebHost.UseUrls(scheme + "://" + host + ":" + port);
if (useTls && serverCert is not null)
{
    builder.WebHost.ConfigureKestrel(options =>
        options.ConfigureHttpsDefaults(https => https.ServerCertificate = serverCert));
}

var app = builder.Build();

app.MapGet("/health", () => Results.Json(new
{
    ok = true,
    product = "MinuAI Pro license server",
    version = "1.0.0",
    scheme,
    signing = signing is not null,
    signingKey = signing is null ? "" : signingPath,
    licenses = store.All().Count
}));

app.MapGet("/", () => Results.Content(AdminPage, "text/html; charset=utf-8"));
app.MapGet("/admin", () => Results.Content(AdminPage, "text/html; charset=utf-8"));

app.MapPost("/api/v1/activate", async (HttpContext ctx) =>
{
    if (signing is null)
        return Results.Json(new { error = "signing_key_missing" }, statusCode: 500);

    var body = await ReadJson(ctx);
    var key = Str(body, "key");
    var machineId = Str(body, "machineId");
    if (key.Length == 0) return Results.Json(new { error = "key_required" }, statusCode: 400);
    if (machineId.Length == 0) return Results.Json(new { error = "machine_required" }, statusCode: 400);

    var record = store.Find(key);
    if (record is null) return Results.Json(new { error = "license_not_found" }, statusCode: 404);
    if (record.Revoked) return Results.Json(new { error = "license_revoked" }, statusCode: 403);
    if (record.ExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow)
        return Results.Json(new { error = "license_expired" }, statusCode: 403);

    var bindError = store.BindMachine(record.Id, machineId);
    if (bindError == "seat_limit")
        return Results.Json(new { error = "seat_limit", seats = record.Seats }, statusCode: 409);
    if (bindError is not null)
        return Results.Json(new { error = bindError }, statusCode: 400);

    var info = new LicenseInfo
    {
        LicenseId = record.Id,
        Edition = "commercial",
        Customer = record.Customer,
        Email = record.Email,
        Machine = MachineId.Normalize(machineId),
        IssuedAt = DateTimeOffset.UtcNow,
        ExpiresAt = record.ExpiresAt,
        Features = record.Features,
        Seats = record.Seats
    };
    var token = LicenseToken.Create(info, signing);
    return Results.Json(new
    {
        ok = true,
        token,
        licenseId = record.Id,
        customer = record.Customer,
        expiresAt = record.ExpiresAt,
        seats = record.Seats
    });
});

app.MapPost("/api/v1/validate", async (HttpContext ctx) =>
{
    var body = await ReadJson(ctx);
    var token = Str(body, "token");
    var machineId = Str(body, "machineId");
    if (token.Length == 0) return Results.Json(new { ok = false, state = "missing" });

    var check = LicenseVerifier.Verify(token, publicKey, machineId, DateTimeOffset.UtcNow);
    if (!check.Valid)
        return Results.Json(new { ok = false, state = StateName(check.State) });

    var record = store.FindById(check.Info!.LicenseId);
    if (record is null) return Results.Json(new { ok = false, state = "revoked" });
    if (record.Revoked) return Results.Json(new { ok = false, state = "revoked" });
    if (record.ExpiresAt is { } expires && expires <= DateTimeOffset.UtcNow)
        return Results.Json(new { ok = false, state = "expired" });

    return Results.Json(new { ok = true, state = "valid", expiresAt = record.ExpiresAt });
});

app.MapPost("/api/v1/deactivate", async (HttpContext ctx) =>
{
    var body = await ReadJson(ctx);
    var token = Str(body, "token");
    var machineId = Str(body, "machineId");
    var check = LicenseVerifier.Verify(token, publicKey, machineId, DateTimeOffset.UtcNow);
    if (!check.Valid) return Results.Json(new { ok = false, state = StateName(check.State) });
    var removed = store.UnbindMachine(check.Info!.LicenseId, machineId);
    return Results.Json(new { ok = true, released = removed });
});

app.MapGet("/api/v1/admin/licenses", (HttpContext ctx) =>
{
    if (!Admin(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
    return Results.Json(new
    {
        licenses = store.All().Select(record => new
        {
            record.Id,
            record.KeyHint,
            record.Customer,
            record.Email,
            record.Seats,
            record.CreatedAt,
            record.ExpiresAt,
            record.Revoked,
            machines = record.Machines,
            record.Features
        })
    });
});

app.MapPost("/api/v1/admin/licenses", async (HttpContext ctx) =>
{
    if (!Admin(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
    var body = await ReadJson(ctx);
    var customer = Str(body, "customer");
    if (customer.Length == 0)
        return Results.Json(new { error = "customer_required" }, statusCode: 400);
    var seats = body.TryGetProperty("seats", out var seatsNode) && seatsNode.TryGetInt32(out var parsed)
        ? parsed
        : 1;
    DateTimeOffset? expires = null;
    var expiresText = Str(body, "expiresAt");
    if (expiresText.Length > 0)
    {
        // Parse with the invariant culture: on fa-IR machines a bare "2030-01-01"
        // would otherwise be read as Persian year 2030 (2651 CE).
        if (!DateTimeOffset.TryParse(expiresText, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var parsedDate))
            return Results.Json(new { error = "invalid_expires" }, statusCode: 400);
        expires = parsedDate;
    }
    var features = body.TryGetProperty("features", out var featuresNode) &&
                   featuresNode.ValueKind == JsonValueKind.Array
        ? featuresNode.EnumerateArray().Select(f => f.GetString() ?? "").Where(f => f.Length > 0).ToList()
        : null;

    var (record, key) = store.Create(customer, Str(body, "email"), seats, expires,
        Str(body, "machine"), features);
    return Results.Json(new
    {
        ok = true,
        key,
        licenseId = record.Id,
        customer = record.Customer,
        seats = record.Seats,
        expiresAt = record.ExpiresAt
    });
});

app.MapPost("/api/v1/admin/licenses/{id}/revoke", (HttpContext ctx, string id) =>
{
    if (!Admin(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
    return Results.Json(new { ok = store.Revoke(id) });
});

app.MapPost("/api/v1/admin/licenses/{id}/restore", (HttpContext ctx, string id) =>
{
    if (!Admin(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
    return Results.Json(new { ok = store.Revoke(id, revoked: false) });
});

app.MapPost("/api/v1/admin/licenses/{id}/release", (HttpContext ctx, string id) =>
{
    if (!Admin(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
    return Results.Json(new { ok = true, released = store.ReleaseMachines(id) });
});

app.MapDelete("/api/v1/admin/licenses/{id}", (HttpContext ctx, string id) =>
{
    if (!Admin(ctx)) return Results.Json(new { error = "unauthorized" }, statusCode: 401);
    return Results.Json(new { ok = store.Delete(id) });
});

Console.WriteLine("MinuAI Pro license server");
Console.WriteLine("  url:   http://" + host + ":" + port);
Console.WriteLine("  data:  " + dataDir);
Console.WriteLine("  key:   " + (signing is null ? "(missing) " + signingPath : signingPath));
Console.WriteLine("  admin: " + adminToken);

var panelUrl = "http://127.0.0.1:" + port + "/admin";
Console.WriteLine("  panel: " + panelUrl);

app.Lifetime.ApplicationStarted.Register(() =>
{
    if (string.Equals(Environment.GetEnvironmentVariable("MINUAI_LICENSE_NO_BROWSER"), "1",
            StringComparison.Ordinal))
        return;
    // The panel is local-only; carrying the admin token in the URL saves the
    // operator from copying it out of the console.
    var target = panelUrl + "?token=" + Uri.EscapeDataString(adminToken);
    try
    {
        var browser = Environment.GetEnvironmentVariable("MINUAI_LICENSE_BROWSER");
        Process.Start(string.IsNullOrWhiteSpace(browser)
            ? new ProcessStartInfo(target) { UseShellExecute = true }
            : new ProcessStartInfo(browser, target) { UseShellExecute = false });
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine("could not open the panel: " + ex.Message);
        Console.Error.WriteLine("open it manually: " + target);
    }
});

app.Run();
return;

bool Admin(HttpContext ctx) =>
    string.Equals(ctx.Request.Headers["X-Admin-Token"].ToString(), adminToken,
        StringComparison.Ordinal);

static int EnvInt(string name, int fallback) =>
    int.TryParse(Environment.GetEnvironmentVariable(name), out var value) ? value : fallback;

static async Task<JsonElement> ReadJson(HttpContext ctx)
{
    try
    {
        using var document = await JsonDocument.ParseAsync(ctx.Request.Body);
        return document.RootElement.Clone();
    }
    catch
    {
        return JsonDocument.Parse("{}").RootElement.Clone();
    }
}

static string Str(JsonElement body, string name) =>
    body.ValueKind == JsonValueKind.Object &&
    body.TryGetProperty(name, out var node) &&
    node.ValueKind == JsonValueKind.String
        ? node.GetString() ?? ""
        : "";

static string StateName(LicenseState state) => state.ToString().ToLowerInvariant();

partial class Program
{
    private const string AdminPage = """
        <!doctype html>
        <html lang="fa" dir="rtl"><head><meta charset="utf-8">
        <title>MinuAI Pro — سرور لایسنس</title>
        <style>
          body{font-family:Segoe UI,Tahoma,sans-serif;background:#0f1115;color:#e6e8ee;margin:0;padding:24px}
          h1{font-size:1.2rem;margin:0 0 16px}
          .card{background:#171a21;border:1px solid #262b36;border-radius:12px;padding:16px;margin-bottom:16px}
          label{display:block;font-size:.8rem;color:#9aa3b2;margin:8px 0 4px}
          input{width:100%;padding:8px;border-radius:8px;border:1px solid #2b303c;background:#0f1115;color:#e6e8ee}
          button{padding:8px 14px;border-radius:8px;border:0;background:#2f6fed;color:#fff;cursor:pointer;margin-top:10px}
          button.ghost{background:#2b303c}
          table{width:100%;border-collapse:collapse;font-size:.8rem}
          td,th{border-bottom:1px solid #262b36;padding:6px;text-align:right}
          code{font-family:Consolas,monospace;direction:ltr;display:inline-block}
          .ok{color:#4ade80}.bad{color:#f87171}
        </style></head><body>
        <div class="card" id="keyWarn" hidden style="border-color:#7f1d1d">
          <b class="bad">Signing key not found / Ú©Ù„ÛŒØ¯ Ø§Ù…Ø¶Ø§ Ù¾ÛŒØ¯Ø§ Ù†Ø´Ø¯</b>
          <p style="margin:6px 0 0;font-size:.8rem;color:#9aa3b2">
            Put <code>private.pem</code> next to this executable, or set
            <code>MINUAI_LICENSE_SIGNING_KEY</code>. Creating a license fails until then.
          </p>
        </div>
        <h1>MinuAI Pro — سرور لایسنس</h1>
        <div class="card">
          <label>توکن مدیر (X-Admin-Token)</label>
          <input id="token" dir="ltr" placeholder="admin token">
          <button id="save" class="ghost">ذخیره</button>
        </div>
        <div class="card">
          <label>مشتری</label><input id="customer">
          <label>ایمیل</label><input id="email" dir="ltr">
          <label>تعداد دستگاه</label><input id="seats" type="number" value="1" min="1">
          <label>انقضا (مثلاً 2027-12-31، خالی = دائمی)</label><input id="expires" dir="ltr">
          <button id="create">ساخت لایسنس</button>
          <p id="created"></p>
        </div>
        <div class="card">
          <button id="refresh" class="ghost">تازه‌سازی فهرست</button>
          <table><thead><tr><th>مشتری</th><th>کلید</th><th>دستگاه‌ها</th><th>انقضا</th><th>وضعیت</th><th></th></tr></thead>
          <tbody id="rows"></tbody></table>
        </div>
        <script>
        const $ = id => document.getElementById(id);
        const fromUrl = new URLSearchParams(location.search).get('token');
        if (fromUrl) localStorage.setItem('minuai.admin', fromUrl.trim());
        $('token').value = localStorage.getItem('minuai.admin') || '';
        $('save').onclick = () => { localStorage.setItem('minuai.admin', $('token').value.trim()); load(); };
        const headers = () => ({ 'X-Admin-Token': $('token').value.trim(), 'Content-Type': 'application/json' });
        async function load() {
          const r = await fetch('/api/v1/admin/licenses', { headers: headers() });
          if (!r.ok) { $('rows').innerHTML = '<tr><td colspan="6" class="bad">توکن نامعتبر است</td></tr>'; return; }
          const data = await r.json();
          $('rows').innerHTML = (data.licenses || []).map(l => `<tr>
            <td>${l.customer}</td><td><code>…-${l.keyHint}</code></td>
            <td><code>${(l.machines || []).join(', ')}</code></td>
            <td>${l.expiresAt ? new Date(l.expiresAt).toLocaleDateString('fa-IR') : 'دائمی'}</td>
            <td class="${l.revoked ? 'bad' : 'ok'}">${l.revoked ? 'لغو شده' : 'فعال'}</td>
            <td><button class="ghost" onclick="toggle('${l.id}',${!l.revoked})">${l.revoked ? 'بازگردانی' : 'لغو'}</button>
                <button class="ghost" onclick="release('${l.id}')">آزادسازی صندلی‌ها</button></td>
          </tr>`).join('') || '<tr><td colspan="6">خالی</td></tr>';
        }
        async function release(id) {
          if (!confirm('همهٔ دستگاه‌های این لایسنس آزاد شوند؟')) return;
          const r = await fetch('/api/v1/admin/licenses/' + id + '/release',
            { method: 'POST', headers: headers() });
          const data = await r.json();
          alert(r.ok ? ('آزاد شد: ' + data.released + ' دستگاه') : 'خطا');
          load();
        }
        async function toggle(id, revoke) {
          await fetch('/api/v1/admin/licenses/' + id + (revoke ? '/revoke' : '/restore'),
            { method: 'POST', headers: headers() });
          load();
        }
        $('create').onclick = async () => {
          const body = { customer: $('customer').value, email: $('email').value,
            seats: Number($('seats').value) || 1, expiresAt: $('expires').value };
          const r = await fetch('/api/v1/admin/licenses', { method: 'POST', headers: headers(),
            body: JSON.stringify(body) });
          const data = await r.json();
          $('created').innerHTML = r.ok
            ? 'کلید: <code>' + data.key + '</code>'
            : '<span class="bad">' + (data.error || 'خطا') + '</span>';
          load();
        };
        $('refresh').onclick = load;
        fetch('/health').then(r => r.json()).then(h => {
          if (!h.signing) $('keyWarn').hidden = false;
        }).catch(() => {});
        load();
        </script></body></html>
        """;
}
