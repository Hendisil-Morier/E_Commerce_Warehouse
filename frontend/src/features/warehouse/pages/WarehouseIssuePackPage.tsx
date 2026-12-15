import React, { useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import {
  ArrowLeft,
  Barcode,
  Box,
  CheckCircle2,
  PackageCheck,
  Printer,
} from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { PageHeader } from "@/components/common/PageHeader";
import { Button } from "@/components/ui/Button";
import { Skeleton } from "@/components/ui/Skeleton";
import { StatusBadge } from "@/components/ui/StatusBadge";
import { ROUTES } from "@/constants/routes";
import { useToast } from "@/hooks/useToast";
import { warehouseService } from "@/services/warehouse.service";
import { getErrorMessage } from "@/utils/errorHandler";

export const WarehouseIssuePackPage: React.FC = () => {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const toast = useToast();
  const queryClient = useQueryClient();
  const issueId = Number(id);

  const [checkedItems, setCheckedItems] = useState(false);
  const [checkedInvoice, setCheckedInvoice] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const issueQuery = useQuery({
    queryKey: ["warehouse", "issue", issueId],
    queryFn: () => warehouseService.getIssueById(issueId),
    enabled: Number.isFinite(issueId) && issueId > 0,
  });

  const packMutation = useMutation({
    mutationFn: () => warehouseService.packIssue(issueId),
    onSuccess: (updated) => {
      toast.success(`Đã đóng gói hoàn tất phiếu xuất ${updated.issueCode}.`);
      queryClient.invalidateQueries({ queryKey: ["warehouse"] });
      navigate(`/warehouse/issues/${issueId}`);
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  if (issueQuery.isLoading) {
    return (
      <div className="ew-card">
        <div className="ew-card-body">
          <Skeleton lines={6} height={24} />
        </div>
      </div>
    );
  }

  if (issueQuery.isError) {
    return (
      <div className="ew-card">
        <ErrorState
          message={getErrorMessage(issueQuery.error)}
          onRetry={() => issueQuery.refetch()}
        />
      </div>
    );
  }

  const issue = issueQuery.data;

  if (!issue) {
    return (
      <div className="ew-card">
        <EmptyState
          icon={<Box size={28} />}
          title="Không tìm thấy phiếu xuất cần đóng gói"
          description="Quay lại danh sách phiếu xuất để chọn phiếu."
          action={
            <Button variant="primary" onClick={() => navigate(ROUTES.WAREHOUSE_ISSUES)}>
              Về danh sách phiếu xuất kho
            </Button>
          }
        />
      </div>
    );
  }

  const totalUnits = issue.totalQuantity;
  const allPicked = issue.details.length > 0 && issue.details.every((d) => d.pickedQuantity >= d.quantity);
  const isPackedOrDone = issue.status === "Packed" || issue.status === "Dispatched";

  const handlePackSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!checkedItems || !checkedInvoice) {
      setError("Vui lòng xác nhận đủ kiểm tra sản phẩm và quy trình đóng gói trước khi hoàn tất.");
      return;
    }

    setError(null);
    packMutation.mutate();
  };

  return (
    <section>
      <Link to={`/warehouse/issues/${issue.issueId}`} className="ew-back-link">
        <ArrowLeft size={15} aria-hidden="true" />
        <span>Quay lại Chi tiết phiếu xuất #{issue.issueCode}</span>
      </Link>

      <PageHeader
        title={`Trạm đóng gói (${issue.issueCode})`}
        subtitle={`Đơn hàng: ${issue.orderCode ?? "Nội bộ"} · ${issue.warehouseName} · Đối chiếu kiện hàng và xác nhận hoàn tất đóng gói.`}
        badge={<StatusBadge status={issue.status} domain="issue" size="md" />}
        actions={
          <Button
            variant="secondary"
            leftIcon={<Barcode size={16} />}
            onClick={() => navigate(`/warehouse/issues/${issue.issueId}/pick`)}
          >
            Quay về Trạm Soạn hàng
          </Button>
        }
      />

      {!allPicked && !isPackedOrDone && (
        <div className="ew-notice ew-notice--danger" style={{ marginBottom: "18px" }}>
          <div className="ew-notice__head">Chưa lấy đủ hàng tại kệ</div>
          Phiếu xuất chỉ được phép đóng gói sau khi đã quét đủ 100% số lượng tại{" "}
          <Link to={`/warehouse/issues/${issue.issueId}/pick`} style={{ textDecoration: "underline", fontWeight: 700 }}>
            Trạm soạn hàng
          </Link>
          .
        </div>
      )}

      <div className="ew-split-detail">
        <div className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">
              <Box size={17} color="var(--color-primary)" aria-hidden="true" />
              <span>Đối chiếu sản phẩm &amp; Xác nhận đóng gói</span>
            </h2>
          </div>

          <form
            className="ew-card-body"
            onSubmit={handlePackSubmit}
            style={{ display: "flex", flexDirection: "column", gap: "14px" }}
          >
            <div className="ew-table-scroll">
              <table className="ew-table">
                <thead>
                  <tr>
                    <th>Sản phẩm / SKU</th>
                    <th>Vị trí kệ</th>
                    <th className="ew-table__cell--right">Đã soạn / Cần</th>
                  </tr>
                </thead>
                <tbody>
                  {issue.details.map((line) => (
                    <tr key={line.issueDetailId}>
                      <td>
                        <div style={{ fontWeight: 700 }}>{line.productName}</div>
                        <div className="ks-tabular" style={{ fontSize: "0.78rem", color: "var(--color-muted)" }}>
                          SKU: {line.sku}
                        </div>
                      </td>
                      <td className="ks-tabular">{line.locationCode}</td>
                      <td className="ew-table__cell--right ks-tabular" style={{ fontWeight: 700 }}>
                        {line.pickedQuantity}/{line.quantity}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <label className="ew-checkbox-row">
              <input
                type="checkbox"
                checked={isPackedOrDone || checkedItems}
                disabled={isPackedOrDone}
                onChange={(e) => setCheckedItems(e.target.checked)}
              />
              <span>Đã đối chiếu đủ {totalUnits} sản phẩm khớp với danh sách soạn hàng ở trên.</span>
            </label>

            <label className="ew-checkbox-row">
              <input
                type="checkbox"
                checked={isPackedOrDone || checkedInvoice}
                disabled={isPackedOrDone}
                onChange={(e) => setCheckedInvoice(e.target.checked)}
              />
              <span>Đã đóng thùng, chèn chống sốc và dán tem niêm phong kiện hàng đầy đủ.</span>
            </label>

            {error && <p className="ew-field__error">{error}</p>}

            {isPackedOrDone ? (
              <div className="ew-notice ew-notice--success">
                <div className="ew-notice__head">
                  <CheckCircle2 size={16} aria-hidden="true" />
                  <span>Phiếu đã đóng gói xong ({issue.status})</span>
                </div>
                Tiếp theo hãy thực hiện <strong>Xuất kho (Dispatch)</strong> tại chi tiết phiếu xuất và tạo vận đơn tại{" "}
                <Link to={ROUTES.WAREHOUSE_SHIPMENTS} style={{ textDecoration: "underline", fontWeight: 700 }}>
                  Quản lý vận đơn
                </Link>
                .
              </div>
            ) : (
              <Button
                type="submit"
                variant="primary"
                size="lg"
                fullWidth
                disabled={!allPicked}
                loading={packMutation.isPending}
                leftIcon={<PackageCheck size={18} />}
              >
                Xác nhận Hoàn tất Đóng gói
              </Button>
            )}
          </form>
        </div>

        <aside className="ew-card">
          <div className="ew-card-head">
            <h2 className="ew-card-title">
              <Printer size={17} color="var(--color-primary)" aria-hidden="true" />
              <span>Thông tin kiện hàng</span>
            </h2>
          </div>
          <div className="ew-card-body">
            <div className="ew-info-list">
              <div className="ew-info-row">
                <span className="ew-info-key">Phiếu xuất</span>
                <span className="ew-info-val ks-tabular">{issue.issueCode}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Đơn hàng</span>
                <span className="ew-info-val ks-tabular">{issue.orderCode ?? "—"}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Kho xuất</span>
                <span className="ew-info-val">{issue.warehouseName}</span>
              </div>
              <div className="ew-info-row">
                <span className="ew-info-key">Tổng số lượng</span>
                <span className="ew-info-val ks-tabular">
                  {totalUnits} SP ({issue.details.length} dòng)
                </span>
              </div>
            </div>
          </div>
        </aside>
      </div>
    </section>
  );
};
