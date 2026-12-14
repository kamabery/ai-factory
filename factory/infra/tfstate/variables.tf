variable "subscription_id" {
  description = "The subscription previews deploy into; the state account is in it too."
  type        = string
}

variable "tenant_id" {
  description = "The subscription's Entra tenant (AZURE_TENANT_ID)."
  type        = string
}

variable "github_owner" {
  description = "The GitHub owner of the target repos."
  type        = string
}

variable "github_owner_id" {
  description = "That owner's numeric id (gh api users/<owner> --jq .id): GitHub puts it in a token's subject, so a renamed or re-registered owner name is not trusted."
  type        = number
}

variable "locked_workflow" {
  description = "The reusable workflow that runs previews' Terraform, <owner>/<repo>/<path>@refs/heads/<branch>. The only one Azure lets sign in as the apply identity."
  type        = string
  default     = "kamabery/ai-factory/.github/workflows/preview-terraform.yml@refs/heads/main"

  validation {
    condition     = can(regex("^[A-Za-z0-9-]+/[A-Za-z0-9._-]+/\\.github/workflows/[A-Za-z0-9._-]+@refs/heads/main$", var.locked_workflow))
    error_message = "locked_workflow must be one exact workflow file on main: a wildcard or another branch would let an agent's branch sign in."
  }
}

variable "location" {
  description = "Azure region."
  type        = string
  default     = "eastus2"
}

variable "resource_group_name" {
  description = "Where the state account lives."
  type        = string
  default     = "rg-factory-tfstate"
}
