// Sonar's rules, so that its findings show up here before a pull request does (see AGENTS.md).
import { defineConfig } from 'eslint/config'
import sonarjs from 'eslint-plugin-sonarjs'
import tseslint from 'typescript-eslint'

export default defineConfig(
  { ignores: ['src/generated'] },
  {
    files: ['**/*.ts'],
    extends: [tseslint.configs.base, sonarjs.configs.recommended],
    languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
    rules: {
      // A forgotten await would answer before the work is done, or lose its error.
      '@typescript-eslint/no-floating-promises': 'error',
      '@typescript-eslint/no-misused-promises': 'error',
      // Not in SonarCloud's profile.
      'sonarjs/different-types-comparison': 'off', // S3403
      'sonarjs/function-return-type': 'off', // S3800
    },
  },
)
