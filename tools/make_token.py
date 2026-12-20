import base64, hashlib, hmac, json, os, sys, time

def b64(b):
    return base64.urlsafe_b64encode(b).rstrip(b"=").decode()

role = sys.argv[1] if len(sys.argv) > 1 else "user"
minutes = int(sys.argv[2]) if len(sys.argv) > 2 else 60
secret = os.environ["JWT_SECRET"].encode()
now = int(time.time())

header = {"alg": "HS256", "typ": "JWT"}
payload = {
    "sub": role + "-user",
    "role": role,
    "iss": os.environ.get("JWT_ISSUER", "scm-4119-issuer"),
    "aud": os.environ.get("JWT_AUDIENCE", "scm-4119-api"),
    "iat": now,
    "exp": now + minutes * 60,
}
signing_input = b64(json.dumps(header).encode()) + "." + b64(json.dumps(payload).encode())
signature = b64(hmac.new(secret, signing_input.encode(), hashlib.sha256).digest())
print(signing_input + "." + signature)
