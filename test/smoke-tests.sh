#!/usr/bin/env bash
# Smoke-tests the Case Triage MCP server over Streamable HTTP using raw JSON-RPC,
# i.e. the same handshake Copilot Studio performs: initialize -> tools/list -> tools/call.
#
# Usage:
#   ./smoke-tests.sh                              # defaults to http://localhost:5099
#   BASE=https://<fqdn> API_KEY=<key> ./smoke-tests.sh
set -euo pipefail

BASE="${BASE:-http://localhost:5099}"
URL="$BASE/mcp"
HDRS=(-H "Content-Type: application/json" -H "Accept: application/json, text/event-stream")
[[ -n "${API_KEY:-}" ]] && HDRS+=(-H "x-api-key: ${API_KEY}")

# Streamable HTTP frames JSON-RPC results as SSE "data:" lines; strip the prefix.
post() { curl -s -X POST "$URL" "${HDRS[@]}" -d "$1" | sed -n 's/^data: //p'; }
text() { python3 -c "import sys,json;print(json.loads(json.load(sys.stdin)['result']['content'][0]['text']))"; }

echo "==> health"; curl -s "$BASE/health"; echo

echo "==> initialize"
post '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"smoke","version":"1.0"}}}' \
  | python3 -c "import sys,json;d=json.load(sys.stdin);print('   serverInfo:',d['result']['serverInfo'],'protocol:',d['result']['protocolVersion'])"

echo "==> tools/list"
post '{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}' \
  | python3 -c "import sys,json;[print('   -',t['name']) for t in json.load(sys.stdin)['result']['tools']]"

echo "==> tools/call triage_case (Strategic/Sev1 worst-case)"
post '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"triage_case","arguments":{"request":{"severity":"Sev1","customerTier":"Strategic","revenueAtRiskUsd":2000000,"affectedUsers":1200,"sentimentScore":-0.8,"openDurationHours":30,"executiveEscalation":true}}}}' \
  | text

echo "==> tools/call evaluate_sla (Enterprise/Sev1, created 100m ago, 24x7)"
CREATED=$(python3 -c "import datetime;print((datetime.datetime.now(datetime.timezone.utc)-datetime.timedelta(minutes=100)).strftime('%Y-%m-%dT%H:%M:%SZ'))")
post "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"evaluate_sla\",\"arguments\":{\"request\":{\"customerTier\":\"Enterprise\",\"severity\":\"Sev1\",\"createdUtc\":\"$CREATED\",\"businessHoursOnly\":false}}}}" \
  | text

echo "==> ALL SMOKE TESTS PASSED"
