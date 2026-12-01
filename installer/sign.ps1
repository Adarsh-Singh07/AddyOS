# Authenticode signing + SHA-256 checksum. Without a certificate this only writes the checksum.
# Set ONE of these (nothing secret is stored in the repo):
#   .pfx file          MACDOCK_PFX, MACDOCK_PFX_PASS
#   cert in the store  MACDOCK_CERT_THUMBPRINT (includes hardware tokens)
#   Azure Trusted Signing  MACDOCK_AZURE_DLIB (Azure.CodeSigning.Dlib.dll), MACDOCK_AZURE_METADATA (metadata.json); sign in with `az login`
#   SignPath           SIGNPATH_API_TOKEN, SIGNPATH_ORGANIZATION_ID, SIGNPATH_PROJECT_SLUG, SIGNPATH_POLICY_SLUG; Install-Module SignPath
param([Parameter(Mandatory)][string[]]$Files)
$ErrorActionPreference = 'Stop'
foreach ($f in $Files) {
    $f = (Resolve-Path -LiteralPath $f).Path
    $signPath = [bool]$env:SIGNPATH_API_TOKEN
    $azure = [bool]($env:MACDOCK_AZURE_DLIB -and $env:MACDOCK_AZURE_METADATA)
    $local = [bool]($env:MACDOCK_PFX -or $env:MACDOCK_CERT_THUMBPRINT)
    if ($signPath -and -not ($azure -or $local)) {
        $signed = "$f.signed"
        Submit-SigningRequest -ApiToken $env:SIGNPATH_API_TOKEN -OrganizationId $env:SIGNPATH_ORGANIZATION_ID -ProjectSlug $env:SIGNPATH_PROJECT_SLUG -SigningPolicySlug $env:SIGNPATH_POLICY_SLUG -InputArtifactPath $f -OutputArtifactPath $signed -WaitForCompletion
        Move-Item -LiteralPath $signed -Destination $f -Force
    }
    elseif ($azure -or $local) {
        $tool = (Get-Command signtool.exe -ErrorAction SilentlyContinue).Source
        if (-not $tool) { $tool = (Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1).FullName }
        if (-not $tool) { throw 'signing is configured but signtool.exe was not found (install the Windows SDK)' }
        if ($azure) { $how = @('/tr', 'http://timestamp.acs.microsoft.com', '/dlib', $env:MACDOCK_AZURE_DLIB, '/dmdf', $env:MACDOCK_AZURE_METADATA) }
        else {
            $how = @('/tr', 'http://timestamp.digicert.com')
            if ($env:MACDOCK_PFX) { $how += '/f', $env:MACDOCK_PFX; if ($env:MACDOCK_PFX_PASS) { $how += '/p', $env:MACDOCK_PFX_PASS } }
            else { $how += '/sha1', $env:MACDOCK_CERT_THUMBPRINT }
        }
        & $tool sign /fd SHA256 /td SHA256 /d "MacDock" @how $f
        if ($LASTEXITCODE -ne 0) { throw "signing failed: $f" }
    }
    if ($signPath -or $azure -or $local) {
        $s = Get-AuthenticodeSignature -LiteralPath $f
        if ($s.Status -ne 'Valid') { throw "signature not valid ($($s.Status)): $f" }
        Write-Host "signed: $f ($($s.SignerCertificate.Subject))"
    } else { Write-Host "not signed (no signing variables set, see sign.ps1): $f" }
    $h = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLower()
    $sum = Join-Path (Split-Path $f) 'SHA256SUMS.txt'
    $lines = @(Get-Content -LiteralPath $sum -ErrorAction SilentlyContinue | Where-Object { $_ -notmatch ([regex]::Escape((Split-Path $f -Leaf)) + '$') })
    Set-Content -LiteralPath $sum ($lines + "$h  $(Split-Path $f -Leaf)") -Encoding ascii
    Write-Host "sha256 $h"
}
