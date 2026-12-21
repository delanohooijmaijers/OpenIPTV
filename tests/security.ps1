$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$app = [Reflection.Assembly]::LoadFile((Join-Path $root 'OpenIPTV.exe'))
$type = $app.GetType('OpenIPTV', $true)
$flags = [Reflection.BindingFlags]'Static, NonPublic'
$cancel = [Threading.CancellationToken]::None

function Invoke-PlayerMethod($name, [object[]]$parameters) {
    try { $type.GetMethod($name, $flags).Invoke($null, $parameters) }
    catch {
        $underlying = $_.Exception
        while ($underlying.InnerException) { $underlying = $underlying.InnerException }
        throw $underlying
    }
}

function Assert-Equal($actual, $expected, $label) {
    if ($actual -cne $expected) { throw "$label failed. Expected $expected, got $actual." }
}

function Assert-Rejected([scriptblock]$operation, $label) {
    try { & $operation | Out-Null }
    catch [IO.InvalidDataException] { return }
    catch [Xml.XmlException] { return }
    throw "$label was accepted."
}

foreach ($ip in '127.0.0.1','10.1.1.1','192.168.1.1','172.31.0.2','169.254.169.254','100.64.1.1','0.0.0.0','224.1.1.1','::1','::ffff:127.0.0.1','fc00::1','fe80::1','2001:db8::1','2002::1') {
    Assert-Equal (Invoke-PlayerMethod PublicAddress @([Net.IPAddress]::Parse($ip))) $false $ip
}
foreach ($ip in '1.1.1.1','2606:4700:4700::1111') {
    Assert-Equal (Invoke-PlayerMethod PublicAddress @([Net.IPAddress]::Parse($ip))) $true $ip
}
Assert-Equal (Invoke-PlayerMethod ArtworkUri @('http://example.org/poster.png')).Scheme 'https' 'HTTPS upgrade'
foreach ($url in 'file:///example.png','https://user:pass@example.org/img.png','https://example.org:8443/img.png') {
    Assert-Equal (Invoke-PlayerMethod ArtworkUri @($url)) $null 'Invalid artwork URL'
}
Assert-Rejected { Invoke-PlayerMethod DownloadArtwork @([uri]'https://127.0.0.1/test.png', $cancel) } 'Local artwork'
Assert-Rejected { Invoke-PlayerMethod ReadBytes @([IO.MemoryStream]::new([byte[]]@(1,2,3)), 2, $cancel) } 'Download byte limit'
Assert-Equal (Invoke-PlayerMethod HasCredentials @([uri]'http://example.org/get.php?username=demo&password=sample')) $true 'Credential query'
Assert-Equal (Invoke-PlayerMethod HasCredentials @([uri]'http://example.org/live/demo/sample/12.ts')) $true 'Credential path'
Assert-Equal (Invoke-PlayerMethod HasCredentials @([uri]'http://example.org/demo/channel.m3u8')) $false 'Plain stream'

function New-TestStream([string]$text) {
    return [IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($text))
}

$fixture = "#EXTM3U" + [Environment]::NewLine + "#EXTINF:-1,Sample station" + [Environment]::NewLine + "https://example.org/a.m3u8"
$progress = [Progress[string]]::new()
$items = @(Invoke-PlayerMethod Parse @((New-TestStream $fixture), '', $false, $progress, $cancel))
Assert-Equal $items.Count 1 'Playlist parsing'
Assert-Equal $items[0].Title 'Sample station' 'Playlist title'
Assert-Rejected { Invoke-PlayerMethod Parse @((New-TestStream ('x' * 16385)), '', $false, $progress, $cancel) } 'Playlist line limit'
Assert-Rejected { Invoke-PlayerMethod Parse @((New-TestStream (("x" + [char]10) * 800001)), '', $false, $progress, $cancel) } 'Playlist item limit'

$api = 'https://example.org/player_api.php?username=demo&password=sample'
$json = '[{"stream_id":123,"stream_icon":"https://example.org/a.jpg","category_ids":[1,2],"plot":"Hello"}]'
$entries = Invoke-PlayerMethod ReadProvider @($api, (New-TestStream $json), $false, $cancel)
Assert-Equal $entries['example.org/movie/123'].Plot 'Hello' 'Streamed catalog'
$entries = Invoke-PlayerMethod ReadProvider @($api, (New-TestStream '[]'), $false, $cancel)
Assert-Equal $entries.Count 0 'Empty catalog'
$oversized = '[{"stream_id":123,"plot":"' + ('x' * 20000) + '"}]'
Assert-Rejected { Invoke-PlayerMethod ReadProvider @($api, (New-TestStream $oversized), $false, $cancel) } 'Catalog field limit'

[byte[]]$pngHeader = @(137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82,0,0,0,100,0,0,0,150,8,2,0,0,0,0,0,0,0)
Assert-Equal (Invoke-PlayerMethod ArtworkDecodeWidth @(,$pngHeader)) 100 'Image dimensions'
$pngHeader[16] = 127
Assert-Rejected { Invoke-PlayerMethod ArtworkDecodeWidth @(,$pngHeader) } 'Oversized image header'
'Security regression checks passed.'
