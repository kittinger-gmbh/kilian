#!/usr/bin/env bash
# Idempotent fallback for infra/identity.bicep (research R8) using `az ad app` / Microsoft Graph.
# Usage: infra/identity-fallback.sh <dev|prod> <app-host>
#   e.g. infra/identity-fallback.sh dev ca-kilian-dev.example.austriaeast.azurecontainerapps.io
# Needs `az login` as a user with Entra "Application Administrator". Safe to re-run.
# Prints the tenant id and client id (non-secret) at the end.
set -euo pipefail

env_name="${1:?usage: $0 <dev|prod> <app-host>}"
app_host="${2:?usage: $0 <dev|prod> <app-host>}"
case "$env_name" in dev | prod) ;; *) echo "environment must be dev or prod" >&2; exit 2 ;; esac

name="kilian-${env_name}"
# Same fixed ids as identity.bicep.
scope_id="15656cfc-3848-4e99-9090-63d6f427edde"
admin_role_id="5a886294-69d1-4eb3-baec-7de0e5ee6e27"
user_role_id="a2fbc867-87cd-4111-9109-c38e244c30b6"

app_json="$(az ad app list --display-name "$name" --query "[?displayName=='${name}'] | [0]" -o json)"
if [[ -z "$app_json" || "$app_json" == "null" ]]; then
  echo "Creating app registration ${name}"
  app_json="$(az ad app create --display-name "$name" --sign-in-audience AzureADMyOrg -o json)"
else
  echo "App registration ${name} exists; updating"
fi
object_id="$(jq -r '.id' <<<"$app_json")"
client_id="$(jq -r '.appId' <<<"$app_json")"

body="$(jq -n \
  --arg cid "$client_id" --arg host "$app_host" \
  --arg scope "$scope_id" --arg admin "$admin_role_id" --arg user "$user_role_id" '{
  signInAudience: "AzureADMyOrg",
  identifierUris: ["api://\($cid)"],
  api: {
    requestedAccessTokenVersion: 2,
    oauth2PermissionScopes: [{
      id: $scope, value: "access_as_user", type: "User", isEnabled: true,
      adminConsentDisplayName: "Access kilian as the signed-in user",
      adminConsentDescription: "Allows the app to call the kilian API on behalf of the signed-in user.",
      userConsentDisplayName: "Access kilian as you",
      userConsentDescription: "Allows the app to call the kilian API on your behalf."
    }]
  },
  appRoles: [
    { id: $admin, value: "Admin", displayName: "Administrator", description: "Full access to kilian, including administration.", allowedMemberTypes: ["User"], isEnabled: true },
    { id: $user,  value: "User",  displayName: "Benutzer",      description: "Standard access to kilian.", allowedMemberTypes: ["User"], isEnabled: true }
  ],
  spa: { redirectUris: ["https://\($host)/", "http://localhost:5173/", "http://localhost:8080/"] }
}')"

# Graph validates preAuthorizedApplications against scopes that are already stored, so the scope
# is created first and the pre-authorisation follows in a second call. Our ids are stable, so both PATCHes are idempotent.
az rest --method PATCH --uri "https://graph.microsoft.com/v1.0/applications/${object_id}" \
  --headers "Content-Type=application/json" --body "$body" >/dev/null

preauth="$(jq -n --arg cid "$client_id" --arg scope "$scope_id" \
  '{api: {preAuthorizedApplications: [{appId: $cid, delegatedPermissionIds: [$scope]}]}}')"
az rest --method PATCH --uri "https://graph.microsoft.com/v1.0/applications/${object_id}" \
  --headers "Content-Type=application/json" --body "$preauth" >/dev/null

# The service principal (enterprise application) is where users get their app roles assigned.
if [[ -z "$(az ad sp list --filter "appId eq '${client_id}'" --query "[0].id" -o tsv)" ]]; then
  echo "Creating service principal"
  az ad sp create --id "$client_id" >/dev/null
fi

echo "Done. Assign the Admin/User roles in Entra -> Enterprise applications -> ${name} -> Users and groups."
echo "TenantId: $(az account show --query tenantId -o tsv)"
echo "ClientId: ${client_id}"
