#!/usr/bin/env bash
# Idempotent fallback for infra/identity.bicep (research R8) using `az ad app` / Microsoft Graph.
# Usage: infra/identity-fallback.sh <dev|prod> <app-host> <app-identity-principal-id>
#   e.g. infra/identity-fallback.sh dev ca-kilian-dev.example.austriaeast.azurecontainerapps.io <principalId of id-kilian-dev>
# Needs `az login` as a user with Entra "Application Administrator" and "Privileged Role Administrator" (the Graph app role
# assignment). Safe to re-run.
# The connector registration gets NO keyCredentials here: KILIAN writes one certificate credential per printer itself
# (feature 011 research R3), so this script never touches that collection. Instead KILIAN's managed identity
# (id-kilian-<env>, its principal id is the third argument) becomes owner of the connector registration and gets the Graph
# application role Application.ReadWrite.OwnedBy.
# Prints the tenant id, client id, connector client id and connector object id (non-secret) at the end.
set -euo pipefail

env_name="${1:?usage: $0 <dev|prod> <app-host>}"
app_host="${2:?usage: $0 <dev|prod> <app-host> <app-identity-principal-id>}"
app_identity_principal_id="${3:?usage: $0 <dev|prod> <app-host> <app-identity-principal-id>}"
case "$env_name" in dev | prod) ;; *) echo "environment must be dev or prod" >&2; exit 2 ;; esac

name="kilian-${env_name}"
# Same fixed ids as identity.bicep.
scope_id="15656cfc-3848-4e99-9090-63d6f427edde"
admin_role_id="5a886294-69d1-4eb3-baec-7de0e5ee6e27"
user_role_id="a2fbc867-87cd-4111-9109-c38e244c30b6"
connector_role_id="3c1f5b0e-7a52-4d3b-9b6e-2f8a41d0c7e9"
connector_name="kilian-label-connector-${env_name}"
# Microsoft Graph (well-known ids): the resource app and its application role Application.ReadWrite.OwnedBy.
graph_app_id="00000003-0000-0000-c000-000000000000"
owned_by_role_id="18a4783c-866b-4cc7-a460-3d5e5662c884"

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
  --arg scope "$scope_id" --arg admin "$admin_role_id" --arg user "$user_role_id" --arg connector "$connector_role_id" '{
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
    { id: $user,  value: "User",  displayName: "Benutzer",      description: "Standard access to kilian.", allowedMemberTypes: ["User"], isEnabled: true },
    { id: $connector, value: "LabelConnector", displayName: "Etikettendrucker-Connector", description: "Lets the label connector in the shop fetch print jobs and report results.", allowedMemberTypes: ["Application"], isEnabled: true }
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

# Label connector (006 research R7, 011 R1): ONE app registration for all printers, its service principal, and the
# LabelConnector app role assigned on kilian's service principal. No keyCredentials (see the header).
connector_json="$(az ad app list --display-name "$connector_name" --query "[?displayName=='${connector_name}'] | [0]" -o json)"
if [[ -z "$connector_json" || "$connector_json" == "null" ]]; then
  echo "Creating app registration ${connector_name}"
  connector_json="$(az ad app create --display-name "$connector_name" --sign-in-audience AzureADMyOrg -o json)"
fi
connector_object_id="$(jq -r '.id' <<<"$connector_json")"
connector_client_id="$(jq -r '.appId' <<<"$connector_json")"

# KILIAN's identity owns the connector registration (needed for Application.ReadWrite.OwnedBy to reach it).
if [[ -z "$(az rest --method GET --uri "https://graph.microsoft.com/v1.0/applications/${connector_object_id}/owners" \
  --query "value[?id=='${app_identity_principal_id}'] | [0].id" -o tsv)" ]]; then
  echo "Making the KILIAN identity an owner of ${connector_name}"
  owner="$(jq -n --arg id "$app_identity_principal_id" '{"@odata.id": "https://graph.microsoft.com/v1.0/directoryObjects/\($id)"}')"
  az rest --method POST --uri "https://graph.microsoft.com/v1.0/applications/${connector_object_id}/owners/\$ref" \
    --headers "Content-Type=application/json" --body "$owner" >/dev/null
fi

if [[ -z "$(az ad sp list --filter "appId eq '${connector_client_id}'" --query "[0].id" -o tsv)" ]]; then
  echo "Creating service principal for ${connector_name}"
  az ad sp create --id "$connector_client_id" >/dev/null
fi

kilian_sp_id="$(az ad sp list --filter "appId eq '${client_id}'" --query "[0].id" -o tsv)"
connector_sp_id="$(az ad sp list --filter "appId eq '${connector_client_id}'" --query "[0].id" -o tsv)"
if [[ -z "$(az rest --method GET --uri "https://graph.microsoft.com/v1.0/servicePrincipals/${kilian_sp_id}/appRoleAssignedTo" \
  --query "value[?principalId=='${connector_sp_id}' && appRoleId=='${connector_role_id}'] | [0].id" -o tsv)" ]]; then
  echo "Assigning LabelConnector to ${connector_name}"
  assignment="$(jq -n --arg p "$connector_sp_id" --arg r "$kilian_sp_id" --arg role "$connector_role_id" \
    '{principalId: $p, resourceId: $r, appRoleId: $role}')"
  az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/${kilian_sp_id}/appRoleAssignedTo" \
    --headers "Content-Type=application/json" --body "$assignment" >/dev/null
fi

# Graph application role Application.ReadWrite.OwnedBy for KILIAN's identity (changes only the applications it owns).
graph_sp_id="$(az ad sp list --filter "appId eq '${graph_app_id}'" --query "[0].id" -o tsv)"
if [[ -z "$(az rest --method GET --uri "https://graph.microsoft.com/v1.0/servicePrincipals/${app_identity_principal_id}/appRoleAssignments" \
  --query "value[?resourceId=='${graph_sp_id}' && appRoleId=='${owned_by_role_id}'] | [0].id" -o tsv)" ]]; then
  echo "Assigning Application.ReadWrite.OwnedBy to the KILIAN identity"
  graph_assignment="$(jq -n --arg p "$app_identity_principal_id" --arg r "$graph_sp_id" --arg role "$owned_by_role_id" \
    '{principalId: $p, resourceId: $r, appRoleId: $role}')"
  az rest --method POST --uri "https://graph.microsoft.com/v1.0/servicePrincipals/${app_identity_principal_id}/appRoleAssignments" \
    --headers "Content-Type=application/json" --body "$graph_assignment" >/dev/null
fi

echo "Done. Assign the Admin/User roles in Entra -> Enterprise applications -> ${name} -> Users and groups."
echo "TenantId: $(az account show --query tenantId -o tsv)"
echo "ClientId: ${client_id}"
echo "LabelConnectorClientId: ${connector_client_id}"
echo "LabelConnectorObjectId: ${connector_object_id}"
