param([string]$Method='tools/list',[string]$Json='{}')
$headers=@{Accept='application/json, text/event-stream';'mcp-session-id'='86dd927a8af44c14a8be965e3ad792d3'}
$payload=@{jsonrpc='2.0';id=2;method=$Method;params=($Json | ConvertFrom-Json)} | ConvertTo-Json -Depth 40 -Compress
$response=Invoke-WebRequest -Uri 'http://127.0.0.1:8080/mcp' -Method Post -ContentType 'application/json' -Headers $headers -Body $payload -TimeoutSec 50
$lines=$response.Content -split "`n" | Where-Object { $_.StartsWith('data: ') }
foreach($line in $lines) {
    $result=$line.Substring(6) | ConvertFrom-Json
    foreach($item in $result.result.content) {
        if($item.type -eq 'image') {
            $path='C:/git/Mouse_Game/ArtEdits/UnityGuardCheck.png'
            [IO.File]::WriteAllBytes($path,[Convert]::FromBase64String($item.data))
            $item.data='[saved to '+$path+']'
        }
    }
    $result | ConvertTo-Json -Depth 40 -Compress
}
