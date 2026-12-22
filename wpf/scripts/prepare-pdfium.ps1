$ErrorActionPreference = 'Stop'
$target = Join-Path $PSScriptRoot '..\pdfium'
$archive = Join-Path $target 'pdfium-win-x64.tgz'
$expected = 'B2618EE0062C49B784D42457F8EC9A7FA600F2068F3A3DA29ABED81966EAE6EC'
New-Item -ItemType Directory -Force $target | Out-Null
if (-not (Test-Path $archive)) {
    Invoke-WebRequest 'https://github.com/bblanchon/pdfium-binaries/releases/download/chromium/8218/pdfium-win-x64.tgz' -OutFile $archive
}
if ((Get-FileHash $archive -Algorithm SHA256).Hash -ne $expected) {
    throw 'PDFium archive SHA-256 verification failed.'
}
tar -xf $archive -C $target
if ($LASTEXITCODE -ne 0) { throw 'PDFium extraction failed.' }
