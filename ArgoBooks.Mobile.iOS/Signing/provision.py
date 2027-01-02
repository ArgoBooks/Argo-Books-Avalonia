#!/usr/bin/env python3
"""Gets the iPhone app's bundle ids, capabilities and App Store provisioning profiles ready through the App Store Connect API."""
# Usage on the release Mac, with APPLE_API_KEY_ID, APPLE_API_ISSUER_ID and APPLE_API_KEY_PATH set: python3 provision.py <certificate.pem>
import base64
import json
import os
import plistlib
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request

API = "https://api.appstoreconnect.apple.com/v1"
APP_ID = "com.argorobots.argobooks"
APP_GROUP = "group.com.argorobots.argobooks"

# Bundle id, its name in the developer account, the profile's name, the output name and the capabilities it needs.
TARGETS = [
    (APP_ID, "Argo Books", "Argo Books App Store", "app_profile", ["APP_GROUPS", "ASSOCIATED_DOMAINS"]),
    (APP_ID + ".widgets", "Argo Books Widgets", "Argo Books Widgets App Store", "widgets_profile", ["APP_GROUPS"]),
    (APP_ID + ".share", "Argo Books Share", "Argo Books Share App Store", "share_profile", ["APP_GROUPS"]),
]

PROFILE_FOLDERS = [
    os.path.expanduser("~/Library/MobileDevice/Provisioning Profiles"),
    os.path.expanduser("~/Library/Developer/Xcode/UserData/Provisioning Profiles"),
]

APP_GROUP_STEPS = (
    "The App Store Connect API cannot create App Groups or attach one to an app id, so this is done once by hand: "
    "at developer.apple.com go to Certificates, Identifiers & Profiles, Identifiers, choose App Groups in the menu "
    f"at the top right, add {APP_GROUP}, then open each of {APP_ID}, {APP_ID}.widgets and {APP_ID}.share, "
    f"choose Configure next to App Groups, tick {APP_GROUP} and save. Then run the release again "
    "(ArgoBooks.Mobile.iOS/Store/app_store/README.txt)."
)


def fail(title, message):
    print(f"::error title={title}::{message}")
    sys.exit(1)


def b64url(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def der_to_raw(signature):
    """openssl writes ECDSA signatures as DER, but a JWT wants r and s as two 32-byte numbers side by side."""
    def read_int(offset):
        assert signature[offset] == 0x02
        length = signature[offset + 1]
        value = signature[offset + 2:offset + 2 + length].lstrip(b"\x00")
        return value.rjust(32, b"\x00"), offset + 2 + length

    offset = 2 if signature[1] < 0x80 else 3
    r, offset = read_int(offset)
    s, _ = read_int(offset)
    return r + s


def token():
    now = int(time.time())
    header = {"alg": "ES256", "kid": os.environ["APPLE_API_KEY_ID"], "typ": "JWT"}
    payload = {"iss": os.environ["APPLE_API_ISSUER_ID"], "iat": now, "exp": now + 15 * 60, "aud": "appstoreconnect-v1"}
    signing_input = f"{b64url(json.dumps(header).encode())}.{b64url(json.dumps(payload).encode())}"
    signature = subprocess.run(
        ["openssl", "dgst", "-sha256", "-sign", os.environ["APPLE_API_KEY_PATH"]],
        input=signing_input.encode(), capture_output=True, check=True,
    ).stdout
    return f"{signing_input}.{b64url(der_to_raw(signature))}"


def call(method, path, body=None, query=None):
    url = API + path
    if query:
        url += "?" + urllib.parse.urlencode(query)
    data = json.dumps(body).encode() if body is not None else None
    for attempt in range(5):
        request = urllib.request.Request(url, data=data, method=method, headers={
            "Authorization": f"Bearer {token()}",
            "Content-Type": "application/json",
        })
        try:
            with urllib.request.urlopen(request, timeout=60) as response:
                text = response.read()
                return json.loads(text) if text else {}
        except urllib.error.HTTPError as error:
            detail = error.read().decode(errors="replace")
            if error.code in (429, 500, 502, 503, 504) and attempt < 4:
                time.sleep(5 * (attempt + 1))
                continue
            fail("App Store Connect refused a request", f"{method} {path} answered {error.code}: {detail}")
    return {}


def certificate_serial(pem_path):
    out = subprocess.run(["openssl", "x509", "-in", pem_path, "-noout", "-serial"], capture_output=True, text=True, check=True).stdout
    return out.strip().split("=", 1)[1].upper().lstrip("0")


def find_certificate(serial):
    found = call("GET", "/certificates", query={"filter[certificateType]": "DISTRIBUTION,IOS_DISTRIBUTION", "limit": "200"})
    for cert in found.get("data", []):
        if cert["attributes"].get("serialNumber", "").upper().lstrip("0") == serial:
            return cert["id"]
    fail("Certificate not found", "The Apple Distribution certificate in IOS_DIST_P12 is not in the developer account, or it was revoked.")


def check_app_record():
    found = call("GET", "/apps", query={"filter[bundleId]": APP_ID, "limit": "5"})
    if not any(app["attributes"].get("bundleId") == APP_ID for app in found.get("data", [])):
        fail("No app in App Store Connect",
             f"Create the Argo Books app in App Store Connect with bundle id {APP_ID} before the first upload "
             "(ArgoBooks.Mobile.iOS/Store/app_store/README.txt).")


def ensure_bundle_id(identifier, name):
    found = call("GET", "/bundleIds", query={"filter[identifier]": identifier, "limit": "200"})
    for bundle in found.get("data", []):
        if bundle["attributes"]["identifier"] == identifier:
            return bundle["id"]
    created = call("POST", "/bundleIds", {"data": {"type": "bundleIds", "attributes": {
        "identifier": identifier, "name": name, "platform": "IOS"}}})
    print(f"Registered the bundle id {identifier}")
    return created["data"]["id"]


def ensure_capabilities(bundle_id, identifier, capabilities):
    found = call("GET", f"/bundleIds/{bundle_id}/bundleIdCapabilities", query={"limit": "200"})
    have = {cap["attributes"]["capabilityType"] for cap in found.get("data", [])}
    for capability in capabilities:
        if capability in have:
            continue
        call("POST", "/bundleIdCapabilities", {"data": {
            "type": "bundleIdCapabilities",
            "attributes": {"capabilityType": capability},
            "relationships": {"bundleId": {"data": {"type": "bundleIds", "id": bundle_id}}},
        }})
        print(f"Turned on {capability} for {identifier}")


def decode_profile(content):
    with tempfile.NamedTemporaryFile(suffix=".mobileprovision", delete=False) as handle:
        handle.write(base64.b64decode(content))
        path = handle.name
    try:
        xml = subprocess.run(["security", "cms", "-D", "-i", path], capture_output=True, check=True).stdout
        return plistlib.loads(xml)
    finally:
        os.unlink(path)


def usable(profile, bundle_id, certificate_id, capabilities):
    attributes = profile["attributes"]
    relationships = profile.get("relationships", {})
    if attributes.get("profileState") != "ACTIVE":
        return False
    if relationships.get("bundleId", {}).get("data", {}).get("id") != bundle_id:
        return False
    if certificate_id not in [c["id"] for c in relationships.get("certificates", {}).get("data", [])]:
        return False
    plist = decode_profile(attributes["profileContent"])
    # A profile made before the App Group or a capability was added does not carry it, so it is made again.
    entitlements = plist.get("Entitlements", {})
    if APP_GROUP not in entitlements.get("com.apple.security.application-groups", []):
        return False
    if "ASSOCIATED_DOMAINS" in capabilities and "com.apple.developer.associated-domains" not in entitlements:
        return False
    return plist["ExpirationDate"].timestamp() - time.time() > 14 * 24 * 3600


def ensure_profile(name, bundle_id, identifier, certificate_id, capabilities):
    found = call("GET", "/profiles", query={
        "filter[name]": name, "filter[profileType]": "IOS_APP_STORE", "include": "bundleId,certificates", "limit": "50"})
    for profile in found.get("data", []):
        if profile["attributes"]["name"] != name:
            continue
        if usable(profile, bundle_id, certificate_id, capabilities):
            return profile["attributes"]["profileContent"]
        call("DELETE", f"/profiles/{profile['id']}")
        print(f"Removed the out-of-date profile {name}")

    created = call("POST", "/profiles", {"data": {
        "type": "profiles",
        "attributes": {"name": name, "profileType": "IOS_APP_STORE"},
        "relationships": {
            "bundleId": {"data": {"type": "bundleIds", "id": bundle_id}},
            "certificates": {"data": [{"type": "certificates", "id": certificate_id}]},
        },
    }})
    content = created["data"]["attributes"]["profileContent"]
    groups = decode_profile(content).get("Entitlements", {}).get("com.apple.security.application-groups", [])
    if APP_GROUP not in groups:
        fail("App Group not set up", f"{identifier} is not in the App Group {APP_GROUP}. {APP_GROUP_STEPS}")
    print(f"Made the profile {name}")
    return content


def install(content):
    data = base64.b64decode(content)
    with tempfile.NamedTemporaryFile(suffix=".mobileprovision", delete=False) as handle:
        handle.write(data)
        path = handle.name
    try:
        xml = subprocess.run(["security", "cms", "-D", "-i", path], capture_output=True, check=True).stdout
    finally:
        os.unlink(path)
    uuid = plistlib.loads(xml)["UUID"]
    for folder in PROFILE_FOLDERS:
        os.makedirs(folder, exist_ok=True)
        with open(os.path.join(folder, f"{uuid}.mobileprovision"), "wb") as handle:
            handle.write(data)
    return uuid


def main():
    if len(sys.argv) != 2:
        fail("Wrong arguments", "Usage: provision.py <certificate.pem>")
    check_app_record()
    certificate_id = find_certificate(certificate_serial(sys.argv[1]))
    outputs = []
    for identifier, bundle_name, profile_name, output, capabilities in TARGETS:
        bundle_id = ensure_bundle_id(identifier, bundle_name)
        ensure_capabilities(bundle_id, identifier, capabilities)
        content = ensure_profile(profile_name, bundle_id, identifier, certificate_id, capabilities)
        uuid = install(content)
        print(f"{identifier}: {profile_name} ({uuid})")
        outputs.append(f"{output}={profile_name}")
    if "GITHUB_OUTPUT" in os.environ:
        with open(os.environ["GITHUB_OUTPUT"], "a") as handle:
            handle.write("\n".join(outputs) + "\n")


if __name__ == "__main__":
    main()
