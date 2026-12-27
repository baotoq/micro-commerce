output "marketplace_url" {
  value = "http://localhost:${local.ports.web.host}"
}

output "argocd_url" {
  value = var.gitops ? "http://localhost:${local.ports.argocd.host}" : null
}

output "argocd_password_command" {
  description = "Prints the password of Argo CD's admin account."
  value       = var.gitops ? "kubectl --context kind-${kind_cluster.marketplace.name} -n argocd get secret argocd-initial-admin-secret -o jsonpath='{.data.password}' | base64 -d" : null
}

output "account_passwords" {
  description = "The seeded Accounts. Show them with: terraform output account_passwords"
  value       = var.gitops ? { for name in ["buyer", "merchant", "operator"] : name => local.password[name] } : null
  sensitive   = true
}

output "image_updater_signing_key" {
  description = "Add this to the GitHub account as a key of type Signing Key. Without it, master refuses the commits with new image tags."
  value       = local.update_images ? trimspace(tls_private_key.image_updater[0].public_key_openssh) : null
}
