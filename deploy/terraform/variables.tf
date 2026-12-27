variable "gitops" {
  description = "Install Argo CD and let it deploy the Marketplace from Git. Turn it off for an empty cluster to use with `aspire deploy`."
  type        = bool
  default     = true
}

variable "repo_url" {
  description = "The Git repository Argo CD reads. It must be readable without credentials."
  type        = string
  default     = "https://github.com/baotoq/micro-commerce.git"
}

variable "revision" {
  description = "The branch of repo_url to deploy. Argo CD Image Updater commits new image tags to it."
  type        = string
  default     = "master"
}

variable "github_token" {
  description = "A fine-grained GitHub token for repo_url with Contents: read and write, for Argo CD Image Updater. Without it the cluster stays on the image tags that are in Git."
  type        = string
  default     = null
  sensitive   = true
}

variable "git_email" {
  description = "The author of the commits with image tags: an address of the GitHub account that has the signing key."
  type        = string
  default     = "23026508+baotoq@users.noreply.github.com"
}
