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
  description = "The branch, tag or commit of repo_url to deploy. The Deliver workflow writes to the gitops branch."
  type        = string
  default     = "gitops"
}
