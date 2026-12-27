// Sonar's rules, so that its findings show up here before a pull request does (see AGENTS.md).
import reactPlugin from '@eslint-react/eslint-plugin'
import { defineConfig } from 'eslint/config'
import a11y from 'eslint-plugin-jsx-a11y-x'
import sonarjs from 'eslint-plugin-sonarjs'
import tseslint from 'typescript-eslint'

export default defineConfig(
  { ignores: ['dist'] },
  {
    files: ['**/*.{ts,tsx}'],
    extends: [tseslint.configs.base, sonarjs.configs.recommended],
    languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
    plugins: { react: reactPlugin, a11y },
    rules: {
      // Not in SonarCloud's profile.
      'sonarjs/different-types-comparison': 'off', // S3403
      'sonarjs/function-return-type': 'off', // S3800
      // SonarCloud runs these too, but takes them from other plugins than sonarjs.
      'react/no-array-index-key': 'error', // S6479
      'react/no-unstable-context-value': 'error', // S6481
      'a11y/prefer-tag-over-role': 'error', // S6819
      'a11y/label-has-associated-control': 'error', // S6853
    },
  },
)
