$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = [Reflection.Assembly]::LoadFile((Join-Path $root 'OpenIPTV.exe'))
$type = $app.GetType('OpenIPTV', $true)
$flags = [Reflection.BindingFlags]'Static, NonPublic'
$cancel = [Threading.CancellationToken]::None
$now = [datetime]::new(2026, 12, 21, 20, 0, 0, [DateTimeKind]::Utc)

function Assert-Guide($condition, [string] $message) {
    if (!$condition) { throw $message }
}

$timestamp = $type.GetMethod('GuideTime', $flags)
foreach ($value in '20261221210000 +0100', '20261221150000 -05:00', '202612212000') {
    $argsIn = [object[]]@($value, $null)
    Assert-Guide ($timestamp.Invoke($null, $argsIn) -and $argsIn[1] -eq $now) "Wrong UTC result for $value"
}

$xml = @'
<?xml version="1.0"?>
<!DOCTYPE tv SYSTEM "https://example.invalid/xmltv.dtd">
<tv>
  <channel id="station.demo"><display-name>Example &amp; News</display-name><display-name>Example News HD</display-name></channel>
  <programme channel="station.demo" start="20261221213000 +0100" stop="20261221220000 +0100"><title>Late News</title></programme>
  <programme channel="station.demo" start="20261221200000 +0100"><title>Early News</title></programme>
  <programme channel="station.demo" start="20261221210000 +0100"><title>Regional Report</title></programme>
  <programme channel="station.demo" start="20261221223000 +0100"><title>Unbounded final programme</title></programme>
</tv>
'@
$stream = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($xml))
try {
    $data = $type.GetMethod('ParseGuide', $flags).Invoke($null, @($stream, $now, $cancel))
}
finally { $stream.Dispose() }
$channel = $data.Channels['station.demo']
Assert-Guide ($channel.Names.Count -eq 2 -and $channel.Names[0] -ceq 'Example & News') 'Channel names were not preserved.'
Assert-Guide ($channel.Schedule.Count -eq 4) 'The XMLTV parser lost programmes.'

$find = $type.GetMethod('FindProgrammes', $flags)
$argsIn = [object[]]@($channel.Schedule, $now.AddTicks(-1), $null, $null)
$null = $find.Invoke($null, $argsIn)
Assert-Guide ($argsIn[2].Title -ceq 'Early News' -and $argsIn[3].Title -ceq 'Regional Report') 'Missing stop time was not inferred from the next start.'
$argsIn = [object[]]@($channel.Schedule, $now, $null, $null)
$null = $find.Invoke($null, $argsIn)
Assert-Guide ($argsIn[2].Title -ceq 'Regional Report' -and $argsIn[3].Title -ceq 'Late News') 'Programme boundary was not handled correctly.'
$argsIn = [object[]]@($channel.Schedule, $now.AddMinutes(70), $null, $null)
$null = $find.Invoke($null, $argsIn)
Assert-Guide ($null -eq $argsIn[2] -and $argsIn[3].Title -ceq 'Unbounded final programme') 'A schedule gap was shown as a current programme.'

# Shift the fixture into today's date so the file loader's rolling window accepts it.
$today = (Get-Date).ToUniversalTime().ToString('yyyyMMdd', [Globalization.CultureInfo]::InvariantCulture)
$raw = [Text.Encoding]::UTF8.GetBytes($xml.Replace('20261221', $today))
$compressed = [IO.MemoryStream]::new()
$zip = [IO.Compression.GZipStream]::new($compressed, [IO.Compression.CompressionLevel]::Fastest, $true)
$zip.Write($raw, 0, $raw.Length)
$zip.Dispose()
try {
    $data = $type.GetMethod('ReadGuideFile', $flags).Invoke($null, @($compressed, $cancel))
    Assert-Guide ($data.Channels['station.demo'].Schedule.Count -eq 4) 'The gzip loader did not read the XMLTV schedule.'
}
finally { $compressed.Dispose() }

$m3u = @'
#EXTM3U
#EXTINF:-1 tvg-id="station.demo" tvg-name="Example &amp; News" group-title="News",Example HD
https://example.invalid/live/news.m3u8
#EXTINF:-1,Other
https://example.invalid/live/other.m3u8
'@
$stream = [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($m3u))
try {
    $items = $type.GetMethod('Parse', $flags).Invoke($null, @($stream, '', $true, [Progress[string]]::new(), $cancel))
    Assert-Guide ($items[0].GuideId -ceq 'station.demo' -and $items[0].GuideName -ceq 'Example & News') 'M3U guide hints were not parsed.'
    Assert-Guide ($items[1].GuideId -ceq '' -and $items[1].GuideName -ceq '') 'Guide hints leaked to the following M3U entry.'
}
finally { $stream.Dispose() }

'XMLTV regression checks passed.'
