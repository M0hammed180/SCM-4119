#!/bin/bash
BASE=${BASE:-http://localhost:5001}
PASS=0; FAIL=0
ADMIN=$(python3 tools/make_token.py admin)
USERT=$(python3 tools/make_token.py user)
EXPIRED=$(python3 tools/make_token.py admin -5)

check() {
  if [ "$2" == "$3" ]; then echo "PASS: $1"; PASS=$((PASS+1));
  else echo "FAIL: $1 (expected $2, got $3)"; FAIL=$((FAIL+1)); fi
}
code() { curl -s -o /dev/null -w "%{http_code}" "$@"; }
post() { code -X POST $BASE/api/rentals -H "Authorization: Bearer $USERT" -H "Content-Type: application/json" -d "$1"; }
avail() { curl -s -H "Authorization: Bearer $USERT" $BASE/api/resources/4119-R1/availability | python3 -c "import sys,json;print(json.load(sys.stdin)['available'])"; }

echo "== Reset and initial state"
check "reset (admin)" 200 "$(code -X POST $BASE/api/reset -H "Authorization: Bearer $ADMIN")"
check "initial capacity 4139" 4139 "$(avail)"

echo "== REST CRUD"
check "create 3x2 -> 201" 201 "$(post '{"resourceId":"4119-R1","customerName":"Ahmed","quantity":3,"days":2}')"
check "available 4133 after create" 4133 "$(avail)"
check "get by id" 200 "$(code $BASE/api/rentals/1 -H "Authorization: Bearer $USERT")"
check "get unknown id -> 404" 404 "$(code $BASE/api/rentals/999 -H "Authorization: Bearer $USERT")"
check "update (admin) -> 200" 200 "$(code -X PUT $BASE/api/rentals/1 -H "Authorization: Bearer $ADMIN" -H "Content-Type: application/json" -d '{"customerName":"Ahmed","quantity":2,"days":2}')"
check "available 4135 after update" 4135 "$(avail)"

echo "== Business rule boundaries"
check "days=0 rejected" 400 "$(post '{"resourceId":"4119-R1","customerName":"A","quantity":1,"days":0}')"
check "days=5 rejected" 400 "$(post '{"resourceId":"4119-R1","customerName":"A","quantity":1,"days":5}')"
check "quantity=0 rejected" 400 "$(post '{"resourceId":"4119-R1","customerName":"A","quantity":0,"days":2}')"
check "missing customer rejected" 400 "$(post '{"resourceId":"4119-R1","quantity":1,"days":2}')"
check "days=1 accepted" 201 "$(post '{"resourceId":"4119-R1","customerName":"A","quantity":1,"days":1}')"
check "days=4 accepted" 201 "$(post '{"resourceId":"4119-R1","customerName":"A","quantity":1,"days":4}')"
check "unknown resource -> 404" 404 "$(post '{"resourceId":"nope","customerName":"A","quantity":1,"days":1}')"
check "state after rejected requests (4139-4-1-4=4130)" 4130 "$(avail)"

echo "== Insufficient capacity (state unchanged)"
check "huge quantity -> 409" 409 "$(post '{"resourceId":"4119-R1","customerName":"A","quantity":5000,"days":1}')"
check "state unchanged after 409" 4130 "$(avail)"

echo "== Cancel and no duplicate release"
check "delete by user -> 403" 403 "$(code -X DELETE $BASE/api/rentals/1 -H "Authorization: Bearer $USERT")"
check "delete by admin -> 204" 204 "$(code -X DELETE $BASE/api/rentals/1 -H "Authorization: Bearer $ADMIN")"
check "available 4134 after cancel" 4134 "$(avail)"
check "second delete -> 409" 409 "$(code -X DELETE $BASE/api/rentals/1 -H "Authorization: Bearer $ADMIN")"
check "no duplicate release (still 4134)" 4134 "$(avail)"

echo "== JWT"
check "no token -> 401" 401 "$(code $BASE/api/rentals/2)"
check "bad token -> 401" 401 "$(code $BASE/api/rentals/2 -H "Authorization: Bearer abc.def.ghi")"
check "expired token -> 401" 401 "$(code $BASE/api/rentals/2 -H "Authorization: Bearer $EXPIRED")"
check "user PUT -> 403" 403 "$(code -X PUT $BASE/api/rentals/2 -H "Authorization: Bearer $USERT" -H "Content-Type: application/json" -d '{"customerName":"A","quantity":1,"days":1}')"

echo "== SOAP"
SOAP_AV=$(curl -s -X POST $BASE/soap -H "Content-Type: text/xml; charset=utf-8" --data @tools/soap-valid.xml | sed -n 's/.*<r:available>\([0-9]*\)<.*/\1/p')
check "SOAP available equals REST" "$(avail)" "$SOAP_AV"
check "SOAP fault for bad resource" 500 "$(code -X POST $BASE/soap -H "Content-Type: text/xml; charset=utf-8" --data @tools/soap-invalid.xml)"

echo "== gRPC failure (only if a container named service-b exists)"
if docker ps --format '{{.Names}}' 2>/dev/null | grep -q '^service-b$'; then
  docker stop service-b > /dev/null
  check "B down -> 503, no success" 503 "$(post '{"resourceId":"4119-R1","customerName":"A","quantity":1,"days":1}')"
  docker start service-b > /dev/null; sleep 5
  check "reset after B restart" 200 "$(code -X POST $BASE/api/reset -H "Authorization: Bearer $ADMIN")"
  check "state restored 4139" 4139 "$(avail)"
else
  echo "SKIP (service-b container not running)"
fi

echo
echo "RESULT: $PASS passed, $FAIL failed"
[ $FAIL -eq 0 ]
