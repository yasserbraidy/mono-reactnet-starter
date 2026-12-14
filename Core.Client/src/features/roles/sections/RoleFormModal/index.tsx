import { useEffect, useMemo, useState } from 'react'
import { useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import Dialog from '@/kit/ui/Dialog'
import Button from '@/kit/ui/Button'
import Input from '@/kit/ui/Input'
import Select from '@/kit/ui/Select'
import { FormItem, Form } from '@/kit/ui/Form'
import type { RoleFormModalProps, RoleFormValues } from '../../interfaces'

const schema = z.object({
    name: z.string().min(1, 'Name required'),
    description: z.string(),
    level: z.number().int().min(0),
    permissionNames: z.array(z.string()).min(0),
})

const levelOptions = [
    { value: 0, label: 'SuperAdmin' },
    { value: 1, label: 'Admin' },
    { value: 2, label: 'User' },
]

const RoleFormModal = ({
    open,
    role,
    allPermissions,
    onClose,
    onSubmit,
}: RoleFormModalProps) => {
    const [submitting, setSubmitting] = useState(false)

    const permissionOptions = useMemo(
        () => allPermissions.map((p) => ({ value: p.name, label: p.name })),
        [allPermissions],
    )

    const {
        control,
        handleSubmit,
        reset,
        formState: { errors },
    } = useForm<RoleFormValues>({
        resolver: zodResolver(schema),
        defaultValues: {
            name: '',
            description: '',
            level: 2,
            workspaceId: null,
            permissionNames: [],
        },
    })

    useEffect(() => {
        if (!open) return
        reset({
            name: role?.name ?? '',
            description: role?.description ?? '',
            level: role?.level ?? 2,
            workspaceId: role?.workspaceId ?? null,
            permissionNames: [],
        })
    }, [open, role, reset])

    const internalSubmit = async (values: RoleFormValues) => {
        setSubmitting(true)
        try {
            await onSubmit(values)
        } finally {
            setSubmitting(false)
        }
    }

    return (
        <Dialog isOpen={open} width={560} onClose={onClose}>
            <h5 className="mb-4 text-lg font-semibold">
                {role ? 'Edit Role' : 'Create Role'}
            </h5>
            <Form
                onSubmit={handleSubmit(
                    (values: RoleFormValues) => void internalSubmit(values),
                )}
            >
                <div className="flex flex-col gap-4">
                    <FormItem
                        label="Name"
                        invalid={Boolean(errors.name)}
                        errorMessage={errors.name?.message}
                    >
                        <Controller
                            name="name"
                            control={control}
                            render={({ field }) => (
                                <Input placeholder="Role name" {...field} />
                            )}
                        />
                    </FormItem>

                    <FormItem
                        label="Description"
                        invalid={Boolean(errors.description)}
                        errorMessage={errors.description?.message}
                    >
                        <Controller
                            name="description"
                            control={control}
                            render={({ field }) => (
                                <Input
                                    textArea
                                    rows={3}
                                    placeholder="Optional"
                                    {...field}
                                />
                            )}
                        />
                    </FormItem>

                    <FormItem
                        label="Level"
                        invalid={Boolean(errors.level)}
                        errorMessage={errors.level?.message}
                    >
                        <Controller
                            name="level"
                            control={control}
                            render={({ field }) => (
                                <Select
                                    options={levelOptions}
                                    value={levelOptions.find(
                                        (o) => o.value === field.value,
                                    )}
                                    onChange={(opt) =>
                                        field.onChange(
                                            (opt as { value: number } | null)
                                                ?.value ?? 2,
                                        )
                                    }
                                />
                            )}
                        />
                    </FormItem>

                    {!role && (
                        <FormItem
                            label="Initial Permissions"
                            invalid={Boolean(errors.permissionNames)}
                            errorMessage={
                                errors.permissionNames?.message as
                                    string | undefined
                            }
                        >
                            <Controller
                                name="permissionNames"
                                control={control}
                                render={({ field }) => (
                                    <Select
                                        isMulti
                                        options={permissionOptions}
                                        value={permissionOptions.filter((o) =>
                                            (field.value ?? []).includes(
                                                o.value,
                                            ),
                                        )}
                                        onChange={(opts) =>
                                            field.onChange(
                                                (opts ?? []).map(
                                                    (o) => o.value,
                                                ),
                                            )
                                        }
                                    />
                                )}
                            />
                        </FormItem>
                    )}
                </div>

                <div className="flex justify-end gap-2 mt-6">
                    <Button
                        variant="default"
                        disabled={submitting}
                        onClick={onClose}
                    >
                        Cancel
                    </Button>
                    <Button variant="solid" type="submit" loading={submitting}>
                        {role ? 'Save' : 'Create'}
                    </Button>
                </div>
            </Form>
        </Dialog>
    )
}

export default RoleFormModal
