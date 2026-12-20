#!/bin/bash
BASE=${BASE:-http://localhost:5001}
cd "$(dirname "$0")/.."
[ -n "$JWT_SECRET" ] || { echo "JWT_SECRET not set: run source ~/.scm-secret"; exit 1; }
mkdir -p evidence docs
ADMIN=$(python3 tools/make_token.py admin)
USERT=$(python3 tools/make_token.py user)
EXPIRED=$(python3 tools/make_token.py admin -5)
H_JSON="Content-Type: application/json"
WSC="dotnet WsClient/bin/Release/net10.0/WsClient.dll"

curl -s -X POST $BASE/api/reset -H "Authorization: Bearer $ADMIN" > /dev/null

echo "== contracts"
curl -s $BASE/soap > docs/RentalService.wsdl
curl -s $BASE/openapi/v1.json > docs/openapi.json
cp ServiceA/Protos/capacity.proto docs/capacity.proto
echo "wsdl bytes: $(wc -c < docs/RentalService.wsdl), openapi bytes: $(wc -c < docs/openapi.json)"
echo "openapi 'example' occurrences: $(grep -o '"example' docs/openapi.json | wc -l)"

echo "== JWT"
{
  echo "--- no token (expect 401)";      curl -i -s $BASE/api/rentals/1 | head -1
  echo "--- invalid token (expect 401)"; curl -i -s $BASE/api/rentals/1 -H "Authorization: Bearer abc.def.ghi" | head -1
  echo "--- expired token (expect 401)"; curl -i -s $BASE/api/rentals/1 -H "Authorization: Bearer $EXPIRED" | head -1
  echo "--- valid user GET (expect 404 or 200, not 401)"; curl -i -s $BASE/api/rentals/1 -H "Authorization: Bearer $USERT" | head -1
  echo "--- user PUT (expect 403)"; curl -i -s -X PUT $BASE/api/rentals/1 -H "Authorization: Bearer $USERT" -H "$H_JSON" -d '{"customerName":"A","quantity":1,"days":1}' | head -1
  echo "--- user DELETE (expect 403)"; curl -i -s -X DELETE $BASE/api/rentals/1 -H "Authorization: Bearer $USERT" | head -1
  echo "--- WebSocket handshake without token (expect failure)"; WS_URL=ws://localhost:5001/ws $WSC 4119-R1
} 2>&1 | tee evidence/jwt-and-roles.log

echo "== WebSocket + REST on one open connection"
( TOKEN=$USERT $WSC 4119-R1 > evidence/websocket-valid-subscription.log 2>&1 & echo $! > /tmp/ws1.pid )
( TOKEN=$USERT $WSC nope-resource > evidence/websocket-validation-error.log 2>&1 & echo $! > /tmp/ws2.pid )
sleep 3
R=$(curl -s -X POST $BASE/api/rentals -H "Authorization: Bearer $USERT" -H "$H_JSON" -d '{"resourceId":"4119-R1","customerName":"Ahmed","quantity":3,"days":2}')
echo "$R" | tee evidence/rest-create-response.json; echo
ID=$(echo "$R" | python3 -c "import sys,json;d=json.load(sys.stdin);print(d.get('id') or d.get('transactionId') or 1)")
sleep 1
curl -s -X PUT $BASE/api/rentals/$ID -H "Authorization: Bearer $ADMIN" -H "$H_JSON" -d '{"customerName":"Ahmed","quantity":2,"days":2}' > evidence/rest-update-response.json
sleep 1
echo "== SOAP (state reflects the REST transaction above)"
{
  echo "--- REST availability"; curl -s $BASE/api/resources/4119-R1/availability -H "Authorization: Bearer $USERT"; echo
  echo "--- SOAP request";  cat tools/soap-valid.xml; echo
  echo "--- SOAP response"; curl -s -X POST $BASE/soap -H "Content-Type: text/xml; charset=utf-8" --data @tools/soap-valid.xml; echo
  echo "--- SOAP Fault request"; cat tools/soap-invalid.xml; echo
  echo "--- SOAP Fault response"; curl -s -i -X POST $BASE/soap -H "Content-Type: text/xml; charset=utf-8" --data @tools/soap-invalid.xml; echo
} 2>&1 | tee evidence/soap.log
curl -s -X DELETE $BASE/api/rentals/$ID -H "Authorization: Bearer $ADMIN" > /dev/null
sleep 2
kill $(cat /tmp/ws1.pid) $(cat /tmp/ws2.pid) 2>/dev/null
echo "--- websocket events"; cat evidence/websocket-valid-subscription.log
echo "--- websocket validation error"; cat evidence/websocket-validation-error.log
curl -s -X POST $BASE/api/reset -H "Authorization: Bearer $ADMIN" > /dev/null
echo "done -> evidence/ docs/"
