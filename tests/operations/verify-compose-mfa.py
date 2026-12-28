"""Enroll the disposable Compose owner and keep the authenticator in memory across web recreation."""

import base64
import hmac
import json
from pathlib import Path
import ssl
import subprocess
import sys
import time
from urllib.error import HTTPError
from urllib.request import build_opener, HTTPCookieProcessor, HTTPRedirectHandler, HTTPSHandler, ProxyHandler, Request


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def totp(key, step):
    digest = hmac.digest(key, step.to_bytes(8, "big"), "sha1")
    offset = digest[-1] & 15
    number = int.from_bytes(digest[offset:offset + 4], "big") & 0x7fffffff
    return f"{number % 1_000_000:06d}"


def get_status(path):
    try:
        with client.open(origin + path, timeout=5) as response:
            return response.status
    except HTTPError as error:
        return error.code


def post(path, **body):
    headers = {"Origin": origin, "Content-Type": "application/json", "X-Krafter-Mfa": "1"}
    request = Request(origin + path, json.dumps(body).encode(), headers)
    with client.open(request, timeout=10) as response:
        return json.load(response)["data"]


def password_challenge(enrolling):
    for attempt in range(90):
        try:
            if get_status("/configuration/urls") == 200:
                break
        except OSError:
            pass
        time.sleep(1)
    else:
        raise SystemExit("Compose portal did not become ready over trusted HTTPS.")

    result = post("/api/tokens", email="owner@example.test", password=owner)
    challenge = result["challenge"]
    if (result.get("requiresTwoFactor") is not True or result.get("tokens") is not None
            or (challenge.get("enrollment") is not None) != enrolling or get_status(catalog) != 401):
        raise SystemExit("Expected an MFA challenge without a session.")
    return challenge["id"]


origin = "https://localhost:8443"
catalog = "/api/rdp/computers"
stage = "initial password challenge"
try:
    owner = input()
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    context.load_verify_locations("localhost.crt")
    client = build_opener(ProxyHandler({}), NoRedirect(), HTTPSHandler(context=context), HTTPCookieProcessor())
    challenge_id = password_challenge(enrolling=True)

    stage = "authenticator enrollment"
    setup = post("/api/two-factor/first-setup", challengeId=challenge_id)
    key = base64.b32decode(setup["sharedKey"])
    setup_step = int(time.time()) // 30
    recovery = post("/api/two-factor/first-confirm", challengeId=setup["enrollmentId"], code=totp(key, setup_step))
    if len(recovery["codes"]) != 10 or get_status(catalog) != 401:
        raise SystemExit("Expected recovery codes without a session.")

    stage = "web recreation without the bootstrap password"
    compose = Path("compose.yml")
    settings = compose.read_text()
    bootstrap = f"admin-password '{owner}'"
    if not owner or settings.count(bootstrap) != 1:
        raise SystemExit("Disposable bootstrap setting missing.")
    compose.write_text(settings.replace(bootstrap, "admin-password ''"))
    subprocess.run([*sys.argv[1:], "up", "-d", "--no-deps", "--force-recreate", "web"], check=True, capture_output=True)

    stage = "enrolled password challenge"
    challenge_id = password_challenge(enrolling=False)
    stage = "fresh authenticator sign-in"
    # Confirmation consumed the setup step. Recreation may already have taken longer than one period.
    time.sleep(max(0, (setup_step + 1) * 30 + 1 - time.time()))
    tokens = post("/api/two-factor/login", challengeId=challenge_id, code=totp(key, int(time.time()) // 30))
    if not tokens["token"] or not tokens["refreshToken"] or get_status(catalog) != 200:
        raise SystemExit("Expected an authenticated computer list after TOTP sign-in.")
except Exception as error:
    # Neither request/response data nor exception text is safe to log.
    reason = f"HTTP {error.code}" if isinstance(error, HTTPError) else type(error).__name__
    raise SystemExit(f"Compose verification failed during {stage} ({reason}).") from None
