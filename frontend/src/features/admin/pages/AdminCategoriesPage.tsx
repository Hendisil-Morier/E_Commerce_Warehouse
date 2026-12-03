import React, { useMemo, useState } from "react";
import { ChevronRight, FolderTree, Pencil, Plus, Power } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { FormField } from "@/components/ui/FormField";
import { Input } from "@/components/ui/Input";
import { Modal } from "@/components/ui/Modal";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { Textarea } from "@/components/ui/Textarea";
import {
  useAdminCategoriesQuery,
  useCreateAdminCategoryMutation,
  useToggleAdminCategoryStatusMutation,
  useUpdateAdminCategoryMutation,
} from "@/features/admin/hooks/useAdminCategories";
import type { AdminCategoryDto } from "@/types/catalog";
import { getErrorMessage } from "@/utils/errorHandler";
interface FlatCategoryRow extends AdminCategoryDto {
  level: number;
}

function buildFlatHierarchy(items: AdminCategoryDto[]): FlatCategoryRow[] {
  const byParent = new Map<number | null, AdminCategoryDto[]>();
  const existingIds = new Set(items.map((c) => c.categoryId));

  for (const item of items) {
    const parentKey =
      item.parentCategoryId !== null && existingIds.has(item.parentCategoryId)
        ? item.parentCategoryId
        : null;
    const bucket = byParent.get(parentKey) ?? [];
    bucket.push(item);
    byParent.set(parentKey, bucket);
  }

  for (const bucket of byParent.values()) {
    bucket.sort((a, b) => a.categoryId - b.categoryId);
  }

  const out: FlatCategoryRow[] = [];
  const visited = new Set<number>();

  const walk = (parentId: number | null, level: number) => {
    const children = byParent.get(parentId) ?? [];
    for (const child of children) {
      if (visited.has(child.categoryId)) continue;
      visited.add(child.categoryId);
      out.push({ ...child, level });
      walk(child.categoryId, level + 1);
    }
  };

  walk(null, 1);
  return out;
}

function getDescendantCategoryIds(
  items: AdminCategoryDto[],
  categoryId: number
): Set<number> {
  const descendants = new Set<number>();
  const remaining = [...items];

  while (remaining.length > 0) {
    const index = remaining.findIndex((item) =>
      item.parentCategoryId === categoryId ||
      (item.parentCategoryId !== null && descendants.has(item.parentCategoryId))
    );
    if (index === -1) break;

    const [category] = remaining.splice(index, 1);
    descendants.add(category.categoryId);
  }

  return descendants;
}

export const AdminCategoriesPage: React.FC = () => {
  const categoriesQuery = useAdminCategoriesQuery();
  const createMutation = useCreateAdminCategoryMutation();
  const updateMutation = useUpdateAdminCategoryMutation();
  const toggleMutation = useToggleAdminCategoryStatusMutation();

  const [modalOpen, setModalOpen] = useState(false);
  const [editingRow, setEditingRow] = useState<FlatCategoryRow | null>(null);
  const [categoryName, setCategoryName] = useState("");
  const [parentCategoryId, setParentCategoryId] = useState("");
  const [description, setDescription] = useState("");
  const [formError, setFormError] = useState<string | null>(null);

  const rows = useMemo(
    () => buildFlatHierarchy(categoriesQuery.data ?? []),
    [categoriesQuery.data]
  );

  const parentOptions = useMemo(
    () => [
      { value: "", label: "(Danh mục gốc — Cấp 1)" },
      ...rows
        .filter((r) =>
          r.categoryId !== editingRow?.categoryId &&
          !getDescendantCategoryIds(categoriesQuery.data ?? [], editingRow?.categoryId ?? -1).has(r.categoryId)
        )
        .map((r) => ({
          value: String(r.categoryId),
          label: `${"— ".repeat(Math.max(0, r.level - 1))}${r.categoryName}`,
        })),
    ],
    [rows, editingRow, categoriesQuery.data]
  );

  const isSaving = createMutation.isPending || updateMutation.isPending;

  const openCreateModal = () => {
    setEditingRow(null);
    setCategoryName("");
    setParentCategoryId("");
    setDescription("");
    setFormError(null);
    setModalOpen(true);
  };

  const openEditModal = (row: FlatCategoryRow) => {
    setEditingRow(row);
    setCategoryName(row.categoryName);
    setParentCategoryId(row.parentCategoryId ? String(row.parentCategoryId) : "");
    setDescription(row.description ?? "");
    setFormError(null);
    setModalOpen(true);
  };

  const handleSave = async (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = categoryName.trim();
    if (!trimmed) {
      setFormError("Vui lòng nhập tên danh mục (CategoryName).");
      return;
    }

    setFormError(null);
    const parentIdNum = parentCategoryId ? Number(parentCategoryId) : null;
    const trimmedDesc = description.trim() || null;

    try {
      if (editingRow) {
        await updateMutation.mutateAsync({
          categoryId: editingRow.categoryId,
          payload: {
            categoryName: trimmed,
            parentCategoryId: parentIdNum,
            description: trimmedDesc,
          },
        });
      } else {
        await createMutation.mutateAsync({
          categoryName: trimmed,
          parentCategoryId: parentIdNum,
          description: trimmedDesc,
        });
      }
      setModalOpen(false);
    } catch (err) {
      setFormError(getErrorMessage(err));
    }
  };

  const handleToggleActive = (row: FlatCategoryRow) => {
    toggleMutation.mutate({
      categoryId: row.categoryId,
      payload: { isActive: !row.isActive },
    });
  };

  return (
    <section>
      <PageHeader
        title="Quản lý cây danh mục ngành hàng (A8)"
        subtitle="Xem, thêm mới, chỉnh sửa và bật/tắt trạng thái hiển thị cây danh mục đa cấp của sàn."
        actions={
          <Button
            variant="primary"
            leftIcon={<Plus size={16} />}
            disabled={categoriesQuery.isLoading || categoriesQuery.isError}
            onClick={openCreateModal}
          >
            Thêm danh mục
          </Button>
        }
      />

      {categoriesQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "24px" }}>
          <Skeleton lines={6} height={20} gap={14} />
        </div>
      ) : categoriesQuery.isError ? (
        <ErrorState
          title="Không thể tải cây danh mục từ API"
          message={getErrorMessage(categoriesQuery.error)}
          onRetry={() => void categoriesQuery.refetch()}
        />
      ) : rows.length === 0 ? (
        <div className="ew-card">
          <EmptyState
            icon={<FolderTree size={28} />}
            title="Chưa có danh mục sản phẩm nào"
            description="Thêm danh mục gốc đầu tiên để phân loại sản phẩm trên sàn."
            action={
              <Button variant="primary" onClick={openCreateModal}>
                Thêm danh mục
              </Button>
            }
          />
        </div>
      ) : (
        <div className="ew-card">
          <div className="ew-table-scroll">
            <table className="ew-table">
              <thead>
                <tr>
                  <th>Cây danh mục (CategoryName)</th>
                  <th>Mã ID</th>
                  <th>Mô tả (Description)</th>
                  <th>Trạng thái (IsActive)</th>
                  <th className="ew-table__cell--right">Thao tác</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((cat) => {
                  const isTogglingRow =
                    toggleMutation.isPending &&
                    toggleMutation.variables?.categoryId === cat.categoryId;
                  return (
                    <tr key={cat.categoryId}>
                      <td>
                        <div
                          style={{
                            display: "flex",
                            alignItems: "center",
                            gap: "8px",
                            paddingLeft: `${Math.max(0, cat.level - 1) * 24}px`,
                          }}
                        >
                          {cat.level === 1 ? (
                            <FolderTree size={16} color="var(--color-primary)" aria-hidden="true" />
                          ) : (
                            <ChevronRight size={14} color="var(--color-muted)" aria-hidden="true" />
                          )}
                          <div>
                            <div style={{ fontWeight: 700, color: "var(--color-dark)" }}>
                              {cat.categoryName}
                            </div>
                            <div style={{ fontSize: "0.75rem", color: "var(--color-muted)" }}>
                              Cấp {cat.level}
                            </div>
                          </div>
                        </div>
                      </td>
                      <td className="ks-tabular">#{cat.categoryId}</td>
                      <td style={{ color: "var(--color-text)", maxWidth: "360px" }}>
                        {cat.description || "—"}
                      </td>
                      <td>
                        <StatusBadge
                          status={cat.isActive ? "Active" : "Inactive"}
                          labelOverride={cat.isActive ? "Đang hiển thị" : "Tạm ẩn"}
                        />
                      </td>
                      <td className="ew-table__cell--right">
                        <div style={{ display: "inline-flex", gap: "6px" }}>
                          <Button
                            variant="secondary"
                            size="sm"
                            leftIcon={<Pencil size={13} />}
                            disabled={toggleMutation.isPending}
                            onClick={() => openEditModal(cat)}
                          >
                            Sửa
                          </Button>
                          <Button
                            variant="secondary"
                            size="sm"
                            leftIcon={<Power size={13} />}
                            loading={isTogglingRow}
                            disabled={toggleMutation.isPending && !isTogglingRow}
                            onClick={() => handleToggleActive(cat)}
                          >
                            {cat.isActive ? "Ẩn" : "Hiện"}
                          </Button>
                        </div>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}

      <Modal
        open={modalOpen}
        onClose={() => {
          if (!isSaving) setModalOpen(false);
        }}
        title={editingRow ? `Sửa danh mục #${editingRow.categoryId}` : "Thêm danh mục mới"}
        size="sm"
        closeDisabled={isSaving}
        closeOnOverlayClick={!isSaving}
        footer={
          <>
            <Button variant="secondary" disabled={isSaving} onClick={() => setModalOpen(false)}>
              Hủy
            </Button>
            <Button
              variant="primary"
              loading={isSaving}
              onClick={(e) => void handleSave(e)}
            >
              Lưu danh mục
            </Button>
          </>
        }
      >
        <form
          onSubmit={(e) => void handleSave(e)}
          style={{ display: "flex", flexDirection: "column", gap: "14px" }}
        >
          <FormField
            label="Tên danh mục (CategoryName)"
            required
            error={formError ?? undefined}
          >
            <Input
              placeholder="VD: Thiết bị thông minh"
              value={categoryName}
              disabled={isSaving}
              hasError={Boolean(formError)}
              onChange={(e) => {
                setCategoryName(e.target.value);
                if (formError) setFormError(null);
              }}
            />
          </FormField>

          <FormField label="Danh mục cha (ParentCategoryId)">
            <Select
              value={parentCategoryId}
              options={parentOptions}
              disabled={isSaving}
              onChange={(e) => setParentCategoryId(e.target.value)}
            />
          </FormField>

          <FormField label="Mô tả (Description)">
            <Textarea
              rows={3}
              placeholder="Mô tả ngắn về nhóm ngành hàng..."
              value={description}
              disabled={isSaving}
              onChange={(e) => setDescription(e.target.value)}
            />
          </FormField>
        </form>
      </Modal>
    </section>
  );
};
