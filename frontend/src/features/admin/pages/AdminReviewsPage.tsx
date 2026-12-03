import React, { useState } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Eye, EyeOff, MessageSquare, RotateCcw, Star } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Pagination } from "@/components/ui/Pagination";
import { SearchInput } from "@/components/ui/SearchInput";
import { Select } from "@/components/ui/Select";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { useToast } from "@/hooks/useToast";
import { reviewService, type AdminReviewApiDto } from "@/services/review.service";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

export const AdminReviewsPage: React.FC = () => {
  const toast = useToast();
  const queryClient = useQueryClient();

  const [search, setSearch] = useState("");
  const [visibilityFilter, setVisibilityFilter] = useState<"ALL" | "VISIBLE" | "HIDDEN">("ALL");
  const [ratingFilter, setRatingFilter] = useState<string>("");
  const [page, setPage] = useState(1);

  const reviewsQuery = useQuery({
    queryKey: ["admin", "reviews", { search, visibilityFilter, ratingFilter, page }],
    queryFn: () =>
      reviewService.getAdminReviews({
        search: search.trim() || undefined,
        isVisible:
          visibilityFilter === "ALL" ? undefined : visibilityFilter === "VISIBLE",
        rating: ratingFilter ? Number(ratingFilter) : undefined,
        page,
        pageSize: 15,
      }),
  });

  const visibilityMutation = useMutation({
    mutationFn: ({ reviewId, isVisible }: { reviewId: number; isVisible: boolean }) =>
      reviewService.setVisibility(reviewId, isVisible),
    onSuccess: async (updated) => {
      await queryClient.invalidateQueries({ queryKey: ["admin", "reviews"] });
      toast.success(
        updated.isVisible
          ? `Đã hiển thị lại đánh giá #${updated.reviewId}.`
          : `Đã ẩn đánh giá #${updated.reviewId} khỏi trang sản phẩm.`
      );
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const data = reviewsQuery.data;
  const items = data?.items ?? [];

  const handleToggle = (item: AdminReviewApiDto) => {
    visibilityMutation.mutate({
      reviewId: item.reviewId,
      isVisible: !item.isVisible,
    });
  };

  return (
    <section>
      <PageHeader
        title="Kiểm duyệt đánh giá sản phẩm"
        subtitle="Xem toàn bộ đánh giá của khách hàng trên sàn và ẩn/hiển thị các nội dung vi phạm tiêu chuẩn cộng đồng."
      />

      <div
        className="ew-card ew-toolbar"
        style={{ marginBottom: "16px", display: "flex", gap: "12px", flexWrap: "wrap", alignItems: "center" }}
      >
        <div className="ew-toolbar__search" style={{ flex: "1 1 260px" }}>
          <SearchInput
            value={search}
            onChange={(v) => {
              setSearch(v);
              setPage(1);
            }}
            placeholder="Tìm theo nội dung, sản phẩm, SKU, tên khách..."
            ariaLabel="Tìm kiếm đánh giá"
          />
        </div>

        <div style={{ width: "170px" }}>
          <Select
            value={visibilityFilter}
            onChange={(e) => {
              setVisibilityFilter(e.target.value as "ALL" | "VISIBLE" | "HIDDEN");
              setPage(1);
            }}
            options={[
              { value: "ALL", label: "Tất cả trạng thái" },
              { value: "VISIBLE", label: "Đang hiển thị" },
              { value: "HIDDEN", label: "Đã ẩn" },
            ]}
          />
        </div>

        <div style={{ width: "150px" }}>
          <Select
            value={ratingFilter}
            onChange={(e) => {
              setRatingFilter(e.target.value);
              setPage(1);
            }}
            options={[
              { value: "", label: "Mọi số sao" },
              { value: "5", label: "5 sao" },
              { value: "4", label: "4 sao" },
              { value: "3", label: "3 sao" },
              { value: "2", label: "2 sao" },
              { value: "1", label: "1 sao" },
            ]}
          />
        </div>

        <Button
          variant="secondary"
          size="sm"
          leftIcon={<RotateCcw size={14} />}
          onClick={() => {
            setSearch("");
            setVisibilityFilter("ALL");
            setRatingFilter("");
            setPage(1);
          }}
        >
          Đặt lại
        </Button>
      </div>

      {reviewsQuery.isLoading ? (
        <div className="ew-card" style={{ padding: "20px" }}>
          <Skeleton lines={6} height={24} gap={12} />
        </div>
      ) : reviewsQuery.isError ? (
        <ErrorState
          title="Không tải được danh sách đánh giá"
          message={getErrorMessage(reviewsQuery.error)}
          onRetry={() => void reviewsQuery.refetch()}
        />
      ) : items.length === 0 ? (
        <EmptyState
          icon={<MessageSquare size={36} />}
          title="Không có đánh giá phù hợp"
          description="Thử thay đổi bộ lọc trạng thái hoặc từ khóa tìm kiếm."
        />
      ) : (
        <div className="ew-card" style={{ overflowX: "auto" }}>
          <table className="ew-table">
            <thead>
              <tr>
                <th>#</th>
                <th>Sản phẩm &amp; Shop</th>
                <th>Khách hàng</th>
                <th>Đánh giá</th>
                <th>Nội dung</th>
                <th>Trạng thái</th>
                <th>Thời gian</th>
                <th style={{ textAlign: "right" }}>Thao tác</th>
              </tr>
            </thead>
            <tbody>
              {items.map((item) => (
                <tr key={item.reviewId}>
                  <td className="ks-tabular">#{item.reviewId}</td>
                  <td>
                    <div style={{ fontWeight: 600 }}>{item.productName}</div>
                    <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                      {item.shopName} · SKU: {item.sku}
                    </div>
                  </td>
                  <td>{item.customerName}</td>
                  <td>
                    <span style={{ display: "inline-flex", alignItems: "center", gap: "4px", color: "#d97706", fontWeight: 600 }}>
                      <Star size={14} fill="#f59e0b" stroke="#f59e0b" />
                      {item.rating}/5
                    </span>
                  </td>
                  <td style={{ maxWidth: "320px", whiteSpace: "pre-line", fontSize: "13px" }}>
                    {item.comment?.trim() || <span style={{ color: "var(--color-muted)" }}>—</span>}
                  </td>
                  <td>
                    <StatusBadge
                      status={item.isVisible ? "Active" : "Inactive"}
                      labelOverride={item.isVisible ? "Hiển thị" : "Đã ẩn"}
                    />
                  </td>
                  <td style={{ fontSize: "12px", color: "var(--color-muted)", whiteSpace: "nowrap" }}>
                    {formatDate(item.createdAt)}
                  </td>
                  <td style={{ textAlign: "right" }}>
                    <Button
                      size="sm"
                      variant={item.isVisible ? "danger" : "secondary"}
                      leftIcon={item.isVisible ? <EyeOff size={14} /> : <Eye size={14} />}
                      loading={
                        visibilityMutation.isPending &&
                        visibilityMutation.variables?.reviewId === item.reviewId
                      }
                      onClick={() => handleToggle(item)}
                    >
                      {item.isVisible ? "Ẩn" : "Hiện"}
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>

          {data && data.totalPages > 1 && (
            <div style={{ padding: "14px 16px" }}>
              <Pagination
                page={data.page}
                pageSize={data.pageSize}
                totalItems={data.totalItems}
                totalPages={data.totalPages}
                onPageChange={setPage}
              />
            </div>
          )}
        </div>
      )}
    </section>
  );
};
