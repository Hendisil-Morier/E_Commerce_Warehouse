import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { PUBLIC_CATALOG_QUERY_KEYS } from "@/features/catalog/hooks/usePublicCatalog";
import { useToast } from "@/hooks/useToast";
import { catalogService } from "@/services/catalog.service";
import type {
  CreateCategoryRequest,
  UpdateCategoryRequest,
  UpdateCategoryStatusRequest,
} from "@/types/catalog";
import { getErrorMessage } from "@/utils/errorHandler";

export const ADMIN_CATEGORIES_QUERY_KEY = ["admin", "categories"] as const;

export function useAdminCategoriesQuery() {
  return useQuery({
    queryKey: ADMIN_CATEGORIES_QUERY_KEY,
    queryFn: () => catalogService.getAdminCategories(),
  });
}

function useInvalidateCategories() {
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: ADMIN_CATEGORIES_QUERY_KEY }),
      queryClient.invalidateQueries({ queryKey: PUBLIC_CATALOG_QUERY_KEYS.categories }),
      queryClient.invalidateQueries({ queryKey: ["categories"] }),
    ]);
}

export function useCreateAdminCategoryMutation() {
  const toast = useToast();
  const invalidate = useInvalidateCategories();

  return useMutation({
    mutationFn: (payload: CreateCategoryRequest) =>
      catalogService.createAdminCategory(payload),
    onSuccess: async (created) => {
      await invalidate();
      toast.success(`Đã tạo danh mục "${created.categoryName}" thành công.`);
    },
    onError: (error) => {
      toast.error(getErrorMessage(error));
    },
  });
}

export function useUpdateAdminCategoryMutation() {
  const toast = useToast();
  const invalidate = useInvalidateCategories();

  return useMutation({
    mutationFn: ({
      categoryId,
      payload,
    }: {
      categoryId: number;
      payload: UpdateCategoryRequest;
    }) => catalogService.updateAdminCategory(categoryId, payload),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(`Đã cập nhật danh mục "${updated.categoryName}".`);
    },
    onError: (error) => {
      toast.error(getErrorMessage(error));
    },
  });
}

export function useToggleAdminCategoryStatusMutation() {
  const toast = useToast();
  const invalidate = useInvalidateCategories();

  return useMutation({
    mutationFn: ({
      categoryId,
      payload,
    }: {
      categoryId: number;
      payload: UpdateCategoryStatusRequest;
    }) => catalogService.updateAdminCategoryStatus(categoryId, payload),
    onSuccess: async (updated) => {
      await invalidate();
      toast.success(
        updated.isActive
          ? `Đã bật hiển thị danh mục "${updated.categoryName}".`
          : `Đã tạm ẩn danh mục "${updated.categoryName}".`
      );
    },
    onError: (error) => {
      toast.error(getErrorMessage(error));
    },
  });
}
