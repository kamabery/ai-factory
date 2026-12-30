import type { ComponentProps } from 'react'
import { cn } from '@/lib/cn'
import { control } from './ui/control'

/** What a person says an issue is; nobody has to know which. */
export function IssueKind({ className, ...props }: ComponentProps<'select'>) {
  return (
    <select name="kind" className={cn(control, className)} {...props}>
      <option value="app">An issue in one app</option>
      <option value="template">A problem in the templates</option>
      <option value="factory">A problem in the factory</option>
      <option value="unsure">Not sure</option>
    </select>
  )
}
