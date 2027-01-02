import { useState, type SubmitEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { PencilIcon, PlusIcon, Trash2Icon } from 'lucide-react'
import { ConfirmButton } from '@/components/confirm'
import { ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { sendJson } from '../api'
import { conflictMessage } from '../lib/forms'
import type { CategoryNode } from '../shop/categories'
import { categoriesQuery } from '../shop/queries'
import { useSession } from '../session'

const conflictMessages: Record<string, string> = {
  'category-has-products': 'That Category holds Products, so it can’t gain children or be deleted.',
  'category-has-children': 'That Category has child Categories, so it can’t be deleted.',
  'category-name-taken': 'A sibling Category already has that name.',
}

/** What the open dialog asks a name for: a new Category, or one that is renamed. */
type NameDialog = { kind: 'add'; parent: CategoryNode | null } | { kind: 'rename'; node: CategoryNode }

/** Admins maintain the Category tree. */
export function CategoryTree() {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const { data: tree = [] } = useQuery(categoriesQuery)
  const change = useMutation({
    mutationFn: ({ path = '', ...request }: { path?: string; method: string; body?: unknown }) =>
      sendJson(`/api/catalog/admin/categories${path}`, { token, ...request }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: categoriesQuery.queryKey }),
  })
  const [dialog, setDialog] = useState<NameDialog | null>(null)

  const save = (name: string) => {
    if (!dialog) return
    setDialog(null)
    if (dialog.kind === 'add') change.mutate({ method: 'POST', body: { name, parentId: dialog.parent?.id ?? null } })
    else if (name !== dialog.node.name) change.mutate({ path: `/${dialog.node.id}`, method: 'PUT', body: { name } })
  }

  const renderNodes = (nodes: CategoryNode[], nested = false) => (
    <ul className={cn('flex flex-col', nested && 'ml-4 border-l pl-2')}>
      {nodes.map((node) => (
        <li key={node.id}>
          <div className="flex items-center gap-1 rounded-2xl px-3 py-1 text-sm hover:bg-muted">
            <span className="mr-auto font-medium">{node.name}</span>
            <Button
              variant="ghost"
              size="icon-sm"
              aria-label={`Add a child to ${node.name}`}
              onClick={() => setDialog({ kind: 'add', parent: node })}
            >
              <PlusIcon />
            </Button>
            <Button variant="ghost" size="icon-sm" aria-label={`Rename ${node.name}`} onClick={() => setDialog({ kind: 'rename', node })}>
              <PencilIcon />
            </Button>
            <ConfirmButton
              trigger={<Button variant="ghost" size="icon-sm" aria-label={`Delete ${node.name}`} />}
              title={`Delete ${node.name}?`}
              description="Buyers can no longer browse this Category."
              action="Delete"
              onConfirm={() => change.mutate({ path: `/${node.id}`, method: 'DELETE' })}
            >
              <Trash2Icon />
            </ConfirmButton>
          </div>
          {node.children.length > 0 && renderNodes(node.children, true)}
        </li>
      ))}
    </ul>
  )

  return (
    <section className="flex max-w-2xl flex-col gap-4">
      <header className="flex items-center justify-between">
        <h3 className="text-lg font-semibold tracking-tight">Categories</h3>
        <Button onClick={() => setDialog({ kind: 'add', parent: null })}>
          <PlusIcon /> Add top-level Category
        </Button>
      </header>
      {change.error && <ErrorAlert>{conflictMessage(change.error, conflictMessages)}</ErrorAlert>}
      {renderNodes(tree)}
      <Dialog open={dialog !== null} onOpenChange={(open) => !open && setDialog(null)}>
        <DialogContent>{dialog && <NameForm dialog={dialog} onSave={save} />}</DialogContent>
      </Dialog>
    </section>
  )
}

function dialogTitle(dialog: NameDialog): string {
  if (dialog.kind === 'rename') return `Rename ${dialog.node.name}`
  return dialog.parent ? `Add a child to ${dialog.parent.name}` : 'Add a top-level Category'
}

function NameForm({ dialog, onSave }: Readonly<{ dialog: NameDialog; onSave: (name: string) => void }>) {
  const [name, setName] = useState(dialog.kind === 'rename' ? dialog.node.name : '')
  const title = dialogTitle(dialog)

  const submit = (e: SubmitEvent) => {
    e.preventDefault()
    onSave(name)
  }

  return (
    <form onSubmit={submit} className="flex flex-col gap-4">
      <DialogHeader>
        <DialogTitle>{title}</DialogTitle>
      </DialogHeader>
      <Input aria-label="Category name" value={name} onChange={(e) => setName(e.target.value)} required />
      <DialogFooter>
        <Button type="submit">Save</Button>
      </DialogFooter>
    </form>
  )
}
