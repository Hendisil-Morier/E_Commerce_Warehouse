import React, { useEffect } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { CheckCircle2, ShieldAlert, XCircle } from "lucide-react";
import { Skeleton } from "@/components/ui/Skeleton";
import { ROUTES } from "@/constants/routes";
import axiosClient from "@/lib/axios";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatCurrency } from "@/utils/formatters";

interface VnPayReturnResultDto {
  success: boolean;
  signatureValid: boolean;
  responseCode: string;
  message: string;
  orderId: number | null;
  orderCode: string | null;
  transactionNo: string | null;
  amount: number;
}

export const VnPayReturnPage: React.FC = () => {
  const queryClient = useQueryClient();
  const [searchParams] = useSearchParams();
  const rawQuery = searchParams.toString();

  const verifyQuery = useQuery({
    queryKey: ["vnpay", "return", rawQuery],
    queryFn: async () => {
      const res = await axiosClient.get<VnPayReturnResultDto>(
        `/api/v1/payments/vnpay/return?${rawQuery}`
      );
      return res.data;
    },
    enabled: Boolean(rawQuery),
    retry: false,
  });

  const data = verifyQuery.data;

  useEffect(() => {
    if (data?.success) {
      void queryClient.invalidateQueries({ queryKey: ["orders"] });
    }
  }, [data?.success, queryClient]);

  return (
    <div className="ks-container" style={{ maxWidth: "620px", padding: "48px 16px" }}>
      <div className="ew-card" style={{ padding: "28px 26px", textAlign: "center" }}>
        {!rawQuery ? (
          <>
            <ShieldAlert size={48} color="#d97706" style={{ margin: "0 auto 12px" }} />
            <h1 style={{ margin: "0 0 8px", fontSize: "20px" }}>Thiếu tham số trả về từ VNPay</h1>
            <p style={{ color: "var(--color-muted)", fontSize: "14px" }}>
              Liên kết xác thực thanh toán không hợp lệ.
            </p>
          </>
        ) : verifyQuery.isLoading ? (
          <Skeleton lines={4} height={24} gap={12} />
        ) : verifyQuery.isError || !data ? (
          <>
            <XCircle size={48} color="#dc2626" style={{ margin: "0 auto 12px" }} />
            <h1 style={{ margin: "0 0 8px", fontSize: "20px" }}>Lỗi xác thực giao dịch VNPay</h1>
            <p style={{ color: "var(--color-muted)", fontSize: "14px" }}>
              {getErrorMessage(verifyQuery.error)}
            </p>
          </>
        ) : data.success ? (
          <>
            <CheckCircle2 size={54} color="#059669" style={{ margin: "0 auto 12px" }} />
            <h1 style={{ margin: "0 0 8px", fontSize: "22px", color: "#065f46" }}>
              Thanh toán VNPay thành công!
            </h1>
            <p style={{ color: "var(--color-muted)", fontSize: "14px", marginBottom: "18px" }}>
              {data.message}
            </p>
            <div
              style={{
                textAlign: "left",
                background: "#f8fafc",
                border: "1px solid var(--color-border)",
                borderRadius: "10px",
                padding: "14px 16px",
                marginBottom: "20px",
                fontSize: "13px",
                display: "flex",
                flexDirection: "column",
                gap: "6px",
              }}
            >
              <div>Mã đơn hàng: <strong>{data.orderCode ?? "—"}</strong></div>
              <div>Mã giao dịch VNPay: <strong>{data.transactionNo ?? "—"}</strong></div>
              <div>Số tiền: <strong className="ks-tabular">{formatCurrency(data.amount)}</strong></div>
              <div>Chữ ký HMAC-SHA512: <strong style={{ color: "#059669" }}>Hợp lệ</strong></div>
            </div>
          </>
        ) : (
          <>
            <XCircle size={54} color="#dc2626" style={{ margin: "0 auto 12px" }} />
            <h1 style={{ margin: "0 0 8px", fontSize: "22px", color: "#991b1b" }}>
              Thanh toán chưa hoàn tất
            </h1>
            <p style={{ color: "var(--color-muted)", fontSize: "14px", marginBottom: "18px" }}>
              {data.message} (Mã phản hồi: {data.responseCode || "N/A"})
            </p>
          </>
        )}

        <div style={{ display: "flex", justifyContent: "center", gap: "10px", flexWrap: "wrap" }}>
          {data?.orderId && (
            <Link to={`/orders/${data.orderId}`} className="ew-btn ew-btn--primary ew-btn--md">
              Xem chi tiết đơn hàng
            </Link>
          )}
          <Link to={ROUTES.ORDERS} className="ew-btn ew-btn--secondary ew-btn--md">
            Đơn hàng của tôi
          </Link>
        </div>
      </div>
    </div>
  );
};
