param([string]$Method='tools/list',[string]$Json='{}')
$uri='http://127.0.0.1:8080/mcp'
$headers=@{Accept='application/json, text/event-stream'}
$init=@{jsonrpc='2.0';id=1;method='initialize';params=@{protocolVersion='2024-11-05';capabilities=@{};clientInfo=@{name='Codex';version='1.0'}}}|ConvertTo-Json -Depth 10 -Compress
$response=Invoke-WebRequest -Uri $uri -Method Post -ContentType 'application/json' -Headers $headers -Body $init -TimeoutSec 15
if($response.Headers['mcp-session-id']){$headers['mcp-session-id']=[string]($response.Headers['mcp-session-id']|Select-Object -First 1)}
$payload=@{jsonrpc='2.0';id=2;method=$Method;params=($Json|ConvertFrom-Json)}|ConvertTo-Json -Depth 40 -Compress
$response=Invoke-WebRequest -Uri $uri -Method Post -ContentType 'application/json' -Headers $headers -Body $payload -TimeoutSec 55
foreach($line in ($response.Content -split "`n")){
    if($line.StartsWith('data: ')){$line.Substring(6)}
}
