import { useState, type FormEvent } from 'react'
import { cn } from 'cn'
import { PencilIcon, PlusIcon, Trash2Icon } from 'lucide-react'
import { ConfirmButton } from '@/components/confirm'
import { ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { ApiError, sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { useCategoryTree, type CategoryNode } from '../marketplace/categories'
import { useSession } from '../session'

const conflictMessages: Record<string, string> = {
  'category-has-products': 'That Category holds Products, so it can’t gain children or be deleted.',
  'category-has-children': 'That Category has child Categories, so it can’t be deleted.',
  'category-name-taken': 'A sibling Category already has that name.',
}

/** What the open dialog asks a name for: a new Category, or one that is renamed. */
type NameDialog = { kind: 'add'; parent: CategoryNode | null } | { kind: 'rename'; node: CategoryNode }

/** Platform Operators maintain the Marketplace-wide Category tree (User Story 6). */
export function CategoryTree() {
  const { token } = useSession()
  const { tree, reload } = useCategoryTree()
  const [error, setError] = useState<string | null>(null)
  const [dialog, setDialog] = useState<NameDialog | null>(null)

  const run = async (action: () => Promise<unknown>) => {
    setError(null)
    try {
      await action()
      reload()
    } catch (e) {
      setError(
        e instanceof ApiError && e.type
          ? (conflictMessages[e.type] ?? errorMessage(e))
          : e instanceof ApiError && e.status === 400
            ? (Object.values(e.errors).flat()[0] ?? errorMessage(e))
            : errorMessage(e),
      )
    }
  }

  const save = (name: string) => {
    if (!dialog) return
    setDialog(null)
    if (dialog.kind === 'add') void run(() => sendJson('/api/ops/categories', { token, body: { name, parentId: dialog.parent?.id ?? null } }))
    else if (name !== dialog.node.name) void run(() => sendJson(`/api/ops/categories/${dialog.node.id}`, { token, method: 'PUT', body: { name } }))
  }
  const remove = (node: CategoryNode) => run(() => sendJson(`/api/ops/categories/${node.id}`, { token, method: 'DELETE' }))

  const renderNodes = (nodes: CategoryNode[], nested = false) => (
    <ul className={cn('flex flex-col', nested && 'ml-4 border-l pl-2')}>
      {nodes.map((node) => (
        <li key={node.id}>
          <div className="flex items-center gap-1 rounded-lg px-2 py-1 text-sm hover:bg-muted">
            <span className="mr-auto font-medium">{node.name}</span>
            <Button variant="ghost" size="icon-sm" aria-label={`Add a child to ${node.name}`} onClick={() => setDialog({ kind: 'add', parent: node })}>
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
              onConfirm={() => void remove(node)}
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
      {error && <ErrorAlert>{error}</ErrorAlert>}
      {renderNodes(tree)}
      <Dialog open={dialog !== null} onOpenChange={(open) => !open && setDialog(null)}>
        <DialogContent>{dialog && <NameForm dialog={dialog} onSave={save} />}</DialogContent>
      </Dialog>
    </section>
  )
}

function NameForm({ dialog, onSave }: { dialog: NameDialog; onSave: (name: string) => void }) {
  const [name, setName] = useState(dialog.kind === 'rename' ? dialog.node.name : '')
  const title = dialog.kind === 'rename' ? `Rename ${dialog.node.name}` : dialog.parent ? `Add a child to ${dialog.parent.name}` : 'Add a top-level Category'

  const submit = (e: FormEvent) => {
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
