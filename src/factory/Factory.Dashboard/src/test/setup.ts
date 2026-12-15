import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach } from 'vitest'

// The Epics view is addressed by its hash (spec 32): a test must not start where the last one ended.
afterEach(() => { cleanup(); history.replaceState(null, '', '/') })
