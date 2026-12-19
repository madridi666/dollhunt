#!/bin/bash
# Uploads the iPhone build to App Store Connect (TestFlight) after Unity Build Automation finishes.
# Needs these environment variables in Build Automation:
#   API_KEY_ID      = Key ID from App Store Connect (e.g. T6TY3735LC)
#   API_ISSUER_ID   = Issuer ID from App Store Connect
#   API_PRIVATE_KEY = full text of the AuthKey_XXXX.p8 file
set -u
echo "=== TestFlight upload ==="

IPA="${UNITY_PLAYER_PATH:-}"
if [ -z "$IPA" ] || [ ! -f "$IPA" ]; then
  IPA=$(find "${WORKSPACE:-.}" "$(dirname "${1:-.}")" -name "*.ipa" 2>/dev/null | head -n 1)
fi
if [ -z "$IPA" ] || [ ! -f "$IPA" ]; then
  echo "ERROR: no .ipa file found"; exit 1
fi
echo "IPA: $IPA"

for v in API_KEY_ID API_ISSUER_ID API_PRIVATE_KEY; do
  if [ -z "${!v:-}" ]; then echo "ERROR: environment variable $v is missing"; exit 1; fi
done

# Rebuild the .p8 file (the text may arrive without its line breaks)
BODY=$(printf '%s' "$API_PRIVATE_KEY" | sed -e 's/-----BEGIN PRIVATE KEY-----//' -e 's/-----END PRIVATE KEY-----//' | tr -d ' \r\n\t')
mkdir -p ~/private_keys
KEYFILE=~/private_keys/AuthKey_${API_KEY_ID}.p8
{
  echo "-----BEGIN PRIVATE KEY-----"
  printf '%s' "$BODY" | fold -w 64
  echo
  echo "-----END PRIVATE KEY-----"
} > "$KEYFILE"

xcrun altool --upload-app -f "$IPA" -t ios --apiKey "$API_KEY_ID" --apiIssuer "$API_ISSUER_ID" --output-format normal
RESULT=$?
rm -f "$KEYFILE"
if [ $RESULT -eq 0 ]; then
  echo "=== Upload to TestFlight succeeded ==="
else
  echo "=== Upload to TestFlight FAILED (code $RESULT) ==="
fi
exit $RESULT
