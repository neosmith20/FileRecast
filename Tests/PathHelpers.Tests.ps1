<#
.SYNOPSIS
    Unit tests of FileConverter.PathHelpers.GenerateFilePathFromTemplate (output file name templates).

.DESCRIPTION
    Loads the built FileConverter.exe (.NET Framework) and checks the generated output paths.
    Run with Windows PowerShell 5.1 (it runs on the .NET Framework):
        powershell -File Tests/PathHelpers.Tests.ps1 -Executable Application/FileConverter/bin/x64/Release/FileConverter.exe
    Based on the regression test of github PR #813 (issue #797).
#>
param([Parameter(Mandatory = $true)][string]$Executable)

$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path $Executable).Path)
$method = $assembly.GetType('FileConverter.PathHelpers').GetMethod('GenerateFilePathFromTemplate')
$outputTypeEnum = $assembly.GetType('FileConverter.OutputType')
$script:count = 0
$script:failures = 0

function Check($label, $inputPath, $template, $expected, $outputType = 'Pdf') {
    $type = [Enum]::Parse($outputTypeEnum, $outputType)
    $actual = $method.Invoke($null, @($inputPath, $type, $template, 3, 12))
    $script:count++
    if ($actual -cne $expected) {
        $script:failures++
        Write-Host "FAIL $label`n  expected: $expected`n  actual:   $actual"
        Write-Host "::error title=PathHelpers test::$label - expected '$expected' but got '$actual'"
    }
    else {
        Write-Host "PASS $label => $actual"
    }
}

# File and folder names that look like template tokens must be kept as they are (issue #797).
Check 'issue797' 'C:\work\99 (O) my file.jpg' '(p)(f)' 'C:\work\99 (O) my file.pdf'
foreach ($token in '(O)', '(o)', '(i)', '(I)', '(d0)', '(D0)', '(filename)', '(f)', '(F)') {
    Check "filename literal $token" "C:\work\99 $token my file.jpg" '(p)(f)' "C:\work\99 $token my file.pdf"
    Check "folder literal $token" "C:\work $token\plain.jpg" '(p)(f)' "C:\work $token\plain.pdf"
}

Check 'explicit tokens and aliases' 'C:\work\photo.JPG' '(path)(filename)-(outputext)-(o)-(O)-(inputext)-(i)-(I)-(n:i)-(n:c)' 'C:\work\photo-pdf-pdf-PDF-JPG-JPG-JPG-3-12.pdf'
Check 'uppercase filename keeps tokens' 'C:\work\my (o) file.jpg' '(p)(F)' 'C:\work\MY (O) FILE.pdf'
Check 'directory indices' 'C:\first\second\photo.jpg' '(d2)\(d1)\(D0)\(f)' 'C:\first\SECOND\photo.pdf'
Check 'inserted directory stays literal' 'C:\first\(O)\photo.jpg' '(d0)\(f)' '(O)\photo.pdf'
Check 'unknown and out of range tokens' 'C:\work\photo.jpg' '(unknown)-(d99)-(d00)-(N:i)-(f)' '(unknown)-(d99)-(d00)-(N:i)-photo.pdf'
Check 'repeated tokens' 'C:\work\(O).jpg' '(f)-(f)-(O)' '(O)-(O)-PDF.pdf'
Check 'empty default template' 'C:\work\(O).jpg' '' 'C:\work\(O).pdf'
Check 'empty input' '' '(p)(f)' 'Invalid input file path (argument 0).'
Check 'date in template' 'C:\work\photo.jpg' '(d:yyyy)-(f)' "$([DateTime]::Now.ToString('yyyy'))-photo.pdf"
Check 'date format output is literal' 'C:\work\photo.jpg' "(d:'(O')" '(O.pdf'
Check 'input without extension' 'C:\work\README' '(p)(f)' 'C:\work\README.pdf'

foreach ($pair in @(@('d', 'documents', 'MyDocuments'), @('m', 'music', 'MyMusic'), @('v', 'videos', 'MyVideos'), @('p', 'pictures', 'MyPictures'))) {
    $folder = [Environment]::GetFolderPath([Environment+SpecialFolder]::$($pair[2])) + '\'
    Check "special folder $($pair[1])" 'C:\work\photo.jpg' "(p:$($pair[0]))(f)" ($folder + 'photo.pdf')
    Check "special folder alias $($pair[1])" 'C:\work\photo.jpg' "(p:$($pair[1]))(f)" ($folder + 'photo.pdf')
}

# Output types whose file extension differs from their name.
Check 'alac uses m4a' 'C:\music\song.flac' '(p)(f)' 'C:\music\song.m4a' 'Alac'
Check 'animated webp uses webp' 'C:\videos\clip.mp4' '(p)(f)' 'C:\videos\clip.webp' 'AnimatedWebp'
Check 'output extension token for alac' 'C:\music\song.flac' '(p)(f).(o)' 'C:\music\song.m4a.m4a' 'Alac'
Check 'tiff' 'C:\work\scan.png' '(p)(f)' 'C:\work\scan.tiff' 'Tiff'

Write-Host "RESULT: $script:count checks; $script:failures failures"
if ($script:failures) { exit 1 }
exit 0
