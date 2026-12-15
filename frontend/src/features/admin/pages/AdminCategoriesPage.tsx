import React, { useMemo, useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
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
import { API_ENDPOINTS } from "@/constants/endpoints";
import { useToast } from "@/hooks/useToast";
import axiosClient from "@/lib/axios";
import { getErrorMessage } from "@/utils/errorHandler";

interface AdminCategoryDto {
  categoryId: number;
  parentCategoryId: number | null;
  categoryName: string;
  description: string | null;
  isActive: boolean;
}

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

export const AdminCategoriesPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const categoriesQuery = useQuery({
    queryKey: ["admin", "categories"],
    queryFn: async () => {
      const res = await axiosClient.get<AdminCategoryDto[]>(API_ENDPOINTS.ADMIN_CATEGORIES.BASE);
      return res.data;
    },
  });

  const invalidateCategories = async () => {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ["admin", "categories"] }),
      queryClient.invalidateQueries({ queryKey: ["categories"] }),
    ]);
  };

  const createMutation = useMutation({
    mutationFn: async (payload: {
      categoryName: string;
      parentCategoryId: number | null;
      description: string | null;
    }) => {
      const res = await axiosClient.post<AdminCategoryDto>(
        API_ENDPOINTS.ADMIN_CATEGORIES.BASE,
        payload
      );
      return res.data;
    },
    onSuccess: async (created) => {
      await invalidateCategories();
      toast.success(`Đã tạo danh mục "${created.categoryName}" thành công.`);
      setModalOpen(false);
    },
    onError: (err) => {
      const msg = getErrorMessage(err);
      setFormError(msg);
      toast.error(msg);
    },
  });

  const updateMutation = useMutation({
    mutationFn: async (payload: {
      categoryId: number;
      categoryName: string;
      parentCategoryId: number | null;
      description: string | null;
    }) => {
      const { categoryId, ...body } = payload;
      const res = await axiosClient.put<AdminCategoryDto>(
        API_ENDPOINTS.ADMIN_CATEGORIES.BY_ID(categoryId),
        body
      );
      return res.data;
    },
    onSuccess: async (updated) => {
      await invalidateCategories();
      toast.success(`Đã cập nhật danh mục "${updated.categoryName}".`);
      setModalOpen(false);
    },
    onError: (err) => {
      const msg = getErrorMessage(err);
      setFormError(msg);
      toast.error(msg);
    },
  });

  const toggleStatusMutation = useMutation({
    mutationFn: async (payload: { categoryId: number; isActive: boolean }) => {
      const res = await axiosClient.patch<AdminCategoryDto>(
        API_ENDPOINTS.ADMIN_CATEGORIES.STATUS(payload.categoryId),
        { isActive: payload.isActive }
      );
      return res.data;
    },
    onSuccess: async (updated) => {
      await invalidateCategories();
      toast.success(
        updated.isActive
          ? `Đã bật hiển thị danh mục "${updated.categoryName}".`
          : `Đã tạm ẩn danh mục "${updated.categoryName}".`
      );
    },
    onError: (err) => {
      toast.error(getErrorMessage(err));
    },
  });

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

  const rootOptions = useMemo(
    () => [
      { value: "", label: "(Danh mục gốc — Cấp 1)" },
      ...rows
        .filter((r) => r.level === 1 && r.categoryId !== editingRow?.categoryId)
        .map((r) => ({ value: String(r.categoryId), label: r.categoryName })),
    ],
    [rows, editingRow]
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

  const handleSave = (e: React.FormEvent) => {
    e.preventDefault();
    const trimmed = categoryName.trim();
    if (!trimmed) {
      setFormError("Vui lòng nhập tên danh mục (CategoryName).");
      return;
    }

    setFormError(null);
    const parentIdNum = parentCategoryId ? Number(parentCategoryId) : null;
    const descVal = description.trim() || null;

    if (editingRow) {
      updateMutation.mutate({
        categoryId: editingRow.categoryId,
        categoryName: trimmed,
        parentCategoryId: parentIdNum,
        description: descVal,
      });
    } else {
      createMutation.mutate({
        categoryName: trimmed,
        parentCategoryId: parentIdNum,
        description: descVal,
      });
    }
  };

  const handleToggleActive = (row: FlatCategoryRow) => {
    toggleStatusMutation.mutate({
      categoryId: row.categoryId,
      isActive: !row.isActive,
    });
  };

  return (
    <section>
      <PageHeader
        title="Quản lý danh mục"
        subtitle="Quản lý cây danh mục sản phẩm trên toàn sàn (bao gồm cả danh mục đang hiển thị và tạm ẩn)."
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
                {rows.map((cat) => (
                  <tr key={cat.categoryId}>
                    <td>
                      <div
                        style={{
                          display: "flex",
                          alignItems: "center",
                          gap: "8px",
                          paddingLeft: cat.level === 2 ? "24px" : cat.level >= 3 ? "44px" : "0",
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
                          onClick={() => openEditModal(cat)}
                        >
                          Sửa
                        </Button>
                        <Button
                          variant="secondary"
                          size="sm"
                          leftIcon={<Power size={13} />}
                          disabled={toggleStatusMutation.isPending}
                          onClick={() => handleToggleActive(cat)}
                        >
                          {cat.isActive ? "Ẩn" : "Hiện"}
                        </Button>
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      <Modal
        open={modalOpen}
        onClose={() => setModalOpen(false)}
        title={editingRow ? `Sửa danh mục #${editingRow.categoryId}` : "Thêm danh mục mới"}
        size="sm"
        footer={
          <>
            <Button variant="secondary" disabled={isSaving} onClick={() => setModalOpen(false)}>
              Hủy
            </Button>
            <Button variant="primary" loading={isSaving} onClick={handleSave}>
              Lưu danh mục
            </Button>
          </>
        }
      >
        <form onSubmit={handleSave} style={{ display: "flex", flexDirection: "column", gap: "14px" }}>
          <FormField label="Tên danh mục (CategoryName)" required>
            <Input
              placeholder="VD: Thiết bị thông minh"
              value={categoryName}
              onChange={(e) => setCategoryName(e.target.value)}
            />
          </FormField>

          <FormField label="Danh mục cha (ParentCategoryId)">
            <Select
              value={parentCategoryId}
              options={rootOptions}
              onChange={(e) => setParentCategoryId(e.target.value)}
            />
          </FormField>

          <FormField label="Mô tả (Description)">
            <Textarea
              rows={3}
              placeholder="Mô tả ngắn về nhóm ngành hàng..."
              value={description}
              onChange={(e) => setDescription(e.target.value)}
            />
          </FormField>

          {formError && <p className="ew-field__error">{formError}</p>}
        </form>
      </Modal>
    </section>
  );
};
