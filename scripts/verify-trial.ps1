# Run the same fixtures against each extracted release, outside the source checkout.
param(
    [Parameter(Mandatory)][string]$Bundle,
    [Parameter(Mandatory)][string]$WorkDir
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false  # Some fixtures must fail.
$era = Join-Path $Bundle $(if ($IsWindows) { 'bin/era.cmd' } else { 'bin/era' })
$trial = Join-Path $Bundle 'examples/trial'
$null = New-Item -ItemType Directory -Path $WorkDir
Copy-Item -LiteralPath (Join-Path $trial 'csv_report.era') -Destination $WorkDir
Push-Location -LiteralPath $WorkDir
try {
    $header = 'product,units,price_cents'
    $cases = @(
        @{ File = 'orders.csv'; Rows = 5; Units = 58; Revenue = '$450.00 (45000 cents)'; Top = 'Backpack ($135.00)' }
        @{ File = 'orders_week2.csv'; Rows = 5; Units = 58; Revenue = '$673.50 (67350 cents)'; Top = 'Headphones ($178.00)' }
        @{ Data = @('Sample,50000,50000'); Rows = 1; Units = 50000; Revenue = '$25000000.00 (2500000000 cents)'; Top = 'Sample ($25000000.00)' }
        @{ Data = @('Pen,1,600','Book,1,1000','Pen,1,600'); Rows = 3; Units = 3; Revenue = '$22.00 (2200 cents)'; Top = 'Pen ($12.00)' }
        @{ Data = @('Mug,3'); Error = 'row 2: expected product,units,price_cents' }
        @{ Data = @('Return,-1,750'); Error = 'row 2: units cannot be negative' }
        @{ Data = @('Item,2,9223372036854775807'); Error = 'row 2: total revenue' }
    )
    & $era check --strict csv_report.era
    if ($LASTEXITCODE) { throw 'Strict CSV report check failed' }
    & $era build csv_report.era -o report.erab
    if ($LASTEXITCODE) { throw 'CSV report compilation failed' }
    foreach ($case in $cases) {
        if ($case.File) {
            Copy-Item -LiteralPath (Join-Path $trial $case.File) -Destination orders.csv -Force
        } else {
            Set-Content -LiteralPath orders.csv -Value (@($header) + $case.Data) -Encoding ascii
        }
        $output = @(& $era report.erab 2>report.err)
        $rc = $LASTEXITCODE
        $errors = Get-Content -Raw -LiteralPath report.err
        if ($case.Error) {
            if (!$rc -or $output.Count -or !$errors -or !$errors.Contains($case.Error)) {
                throw "Expected rejection '$($case.Error)'. Got $rc / $output / $errors"
            }
        } else {
            $expected = @('=== Order Report: orders.csv ===', "Rows:          $($case.Rows)",
                "Total units:   $($case.Units)", "Total revenue: $($case.Revenue)", "Top product:   $($case.Top)")
            if ($rc -or ($output -join '|') -cne ($expected -join '|')) {
                throw "Expected $expected. Got $rc / $output / $errors"
            }
        }
    }
    Write-Host "Passed $($cases.Count) packaged CSV checks"
} finally {
    Pop-Location
}
# The final negative case intentionally returned nonzero.
exit 0
