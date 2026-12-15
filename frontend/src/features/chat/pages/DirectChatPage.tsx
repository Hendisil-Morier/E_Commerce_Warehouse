import React, { useEffect, useRef, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { MessageCircle, Send, Store, User } from "lucide-react";
import { EmptyState } from "@/components/common/EmptyState";
import { ErrorState } from "@/components/common/ErrorState";
import { Button } from "@/components/ui/Button";
import { Input } from "@/components/ui/Input";
import { Skeleton } from "@/components/ui/Skeleton";
import { useToast } from "@/hooks/useToast";
import { chatService, type ChatMessageApiDto } from "@/services/chat.service";
import { useAuthStore } from "@/stores/authStore";
import { getErrorMessage } from "@/utils/errorHandler";
import { formatDate } from "@/utils/formatters";

interface DirectChatPageProps {
  mode: "customer" | "seller";
}

export const DirectChatPage: React.FC<DirectChatPageProps> = ({ mode }) => {
  const [searchParams, setSearchParams] = useSearchParams();
  const toast = useToast();
  const queryClient = useQueryClient();
  const currentUserId = useAuthStore((s) => s.user?.userId ?? null);

  const initialConvId = Number(searchParams.get("conversationId") || 0) || null;
  const shopIdParam = Number(searchParams.get("shopId") || 0) || null;

  const [activeConvId, setActiveConvId] = useState<number | null>(initialConvId);
  const [draft, setDraft] = useState("");
  const [hubStatus, setHubStatus] = useState<"connecting" | "connected" | "offline">("offline");
  const messagesEndRef = useRef<HTMLDivElement | null>(null);
  const connectionRef = useRef<ReturnType<typeof chatService.createHubConnection> | null>(null);
  const joinedConvIdRef = useRef<number | null>(null);
  const effectiveConvIdRef = useRef<number | null>(null);

  // Tự mở/tạo hội thoại nếu có ?shopId=... từ trang SP/Shop
  const startConvMutation = useMutation({
    mutationFn: (shopId: number) => chatService.startConversation(shopId),
    onSuccess: async (conv) => {
      await queryClient.invalidateQueries({ queryKey: ["chat", "conversations", mode] });
      setActiveConvId(conv.conversationId);
      setSearchParams({ conversationId: String(conv.conversationId) }, { replace: true });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  useEffect(() => {
    if (mode === "customer" && shopIdParam && !activeConvId && !startConvMutation.isPending) {
      startConvMutation.mutate(shopIdParam);
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mode, shopIdParam]);

  const conversationsQuery = useQuery({
    queryKey: ["chat", "conversations", mode],
    queryFn: () => chatService.getConversations(mode),
    refetchInterval: 15_000,
  });

  const conversations = conversationsQuery.data ?? [];
  const effectiveConvId = activeConvId ?? conversations[0]?.conversationId ?? null;
  const activeConversation = conversations.find((c) => c.conversationId === effectiveConvId) ?? null;

  const messagesQuery = useQuery({
    queryKey: ["chat", "messages", effectiveConvId],
    queryFn: () => chatService.getMessages(effectiveConvId!),
    enabled: effectiveConvId !== null,
    refetchInterval: hubStatus === "connected" ? false : 8_000,
  });

  const liveMessages = messagesQuery.data ?? [];

  useEffect(() => {
    effectiveConvIdRef.current = effectiveConvId;
  }, [effectiveConvId]);

  // Duy trì 1 kết nối SignalR duy nhất trong vòng đời trang chat; chuyển hội thoại chỉ gọi Leave/Join
  useEffect(() => {
    let disposed = false;
    const connection = chatService.createHubConnection();
    connectionRef.current = connection;

    connection.on("ReceiveMessage", (msg: ChatMessageApiDto) => {
      const currentId = effectiveConvIdRef.current;
      if (currentId !== null && msg.conversationId === currentId) {
        queryClient.setQueryData<ChatMessageApiDto[]>(
          ["chat", "messages", currentId],
          (prev = []) => (prev.some((m) => m.messageId === msg.messageId) ? prev : [...prev, msg])
        );
      }
      void queryClient.invalidateQueries({ queryKey: ["chat", "conversations", mode] });
    });

    connection.onreconnecting(() => {
      if (!disposed) setHubStatus("connecting");
    });

    connection.onreconnected(() => {
      if (!disposed) {
        setHubStatus("connected");
        const targetId = effectiveConvIdRef.current;
        if (targetId !== null) {
          joinedConvIdRef.current = targetId;
          void connection.invoke("JoinConversation", targetId).catch(() => {});
        }
      }
    });

    connection.onclose(() => {
      if (!disposed) setHubStatus("offline");
    });

    connection
      .start()
      .then(() => {
        if (disposed) return;
        setHubStatus("connected");
        const targetId = effectiveConvIdRef.current;
        if (targetId !== null) {
          joinedConvIdRef.current = targetId;
          return connection.invoke("JoinConversation", targetId);
        }
      })
      .catch(() => {
        if (!disposed) setHubStatus("offline");
      });

    return () => {
      disposed = true;
      const joinedId = joinedConvIdRef.current;
      joinedConvIdRef.current = null;
      connectionRef.current = null;
      if (joinedId !== null) {
        void connection.invoke("LeaveConversation", joinedId).catch(() => {});
      }
      void connection.stop();
    };
  }, [mode, queryClient]);

  // Khi người dùng đổi hội thoại trên kết nối đã mở -> Leave phòng cũ, Join phòng mới
  useEffect(() => {
    const connection = connectionRef.current;
    if (!connection || hubStatus !== "connected") return;

    const prevId = joinedConvIdRef.current;
    if (prevId === effectiveConvId) return;

    if (prevId !== null) {
      void connection.invoke("LeaveConversation", prevId).catch(() => {});
    }
    joinedConvIdRef.current = effectiveConvId;
    if (effectiveConvId !== null) {
      void connection.invoke("JoinConversation", effectiveConvId).catch(() => {});
    }
  }, [effectiveConvId, hubStatus]);

  useEffect(() => {
    messagesEndRef.current?.scrollIntoView({ behavior: "smooth" });
  }, [liveMessages.length]);

  const sendMutation = useMutation({
    mutationFn: () => chatService.sendMessage(effectiveConvId!, draft.trim()),
    onSuccess: (sent) => {
      setDraft("");
      queryClient.setQueryData<ChatMessageApiDto[]>(
        ["chat", "messages", effectiveConvId],
        (prev = []) => (prev.some((m) => m.messageId === sent.messageId) ? prev : [...prev, sent])
      );
      void queryClient.invalidateQueries({ queryKey: ["chat", "conversations", mode] });
    },
    onError: (err) => toast.error(getErrorMessage(err)),
  });

  const handleSend = (e: React.FormEvent) => {
    e.preventDefault();
    if (!effectiveConvId || !draft.trim()) return;
    sendMutation.mutate();
  };

  return (
    <div
      className="ew-card"
      style={{
        display: "grid",
        gridTemplateColumns: "300px 1fr",
        minHeight: "560px",
        overflow: "hidden",
      }}
    >
      {/* Danh sách hội thoại */}
      <aside
        style={{
          borderRight: "1px solid var(--color-border)",
          display: "flex",
          flexDirection: "column",
          background: "#f8fafc",
        }}
      >
        <div style={{ padding: "14px 16px", borderBottom: "1px solid var(--color-border)", background: "#fff" }}>
          <div style={{ fontWeight: 700, fontSize: "15px", display: "flex", alignItems: "center", gap: "8px" }}>
            <MessageCircle size={18} color="var(--color-primary)" />
            <span>{mode === "seller" ? "Tin nhắn từ Khách hàng" : "Tin nhắn với Gian hàng"}</span>
          </div>
          <div style={{ fontSize: "11px", color: hubStatus === "connected" ? "#059669" : "var(--color-muted)", marginTop: "3px" }}>
            {hubStatus === "connected"
              ? "● Kết nối thời gian thực (SignalR)"
              : hubStatus === "connecting"
              ? "○ Đang kết nối..."
              : "○ Chế độ đồng bộ định kỳ"}
          </div>
        </div>

        <div style={{ flex: 1, overflowY: "auto" }}>
          {conversationsQuery.isLoading ? (
            <div style={{ padding: "14px" }}>
              <Skeleton lines={4} height={24} gap={10} />
            </div>
          ) : conversationsQuery.isError ? (
            <div style={{ padding: "14px" }}>
              <ErrorState
                title="Lỗi tải hội thoại"
                message={getErrorMessage(conversationsQuery.error)}
                onRetry={() => void conversationsQuery.refetch()}
              />
            </div>
          ) : conversations.length === 0 ? (
            <div style={{ padding: "24px 16px", textAlign: "center", fontSize: "13px", color: "var(--color-muted)" }}>
              {mode === "seller"
                ? "Chưa có khách hàng nào nhắn tin cho gian hàng của bạn."
                : "Chưa có cuộc hội thoại nào. Hãy nhấn 'Nhắn tin với Shop' trên trang sản phẩm."}
            </div>
          ) : (
            conversations.map((conv) => {
              const selected = conv.conversationId === effectiveConvId;
              const title = mode === "seller" ? conv.customerName : conv.shopName;
              return (
                <button
                  key={conv.conversationId}
                  type="button"
                  onClick={() => setActiveConvId(conv.conversationId)}
                  style={{
                    width: "100%",
                    textAlign: "left",
                    padding: "12px 14px",
                    border: "none",
                    borderBottom: "1px solid var(--color-border)",
                    background: selected ? "#ecfdf5" : "transparent",
                    cursor: "pointer",
                    display: "flex",
                    flexDirection: "column",
                    gap: "4px",
                  }}
                >
                  <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", gap: "8px" }}>
                    <strong style={{ fontSize: "13px", color: "var(--color-dark)", display: "flex", alignItems: "center", gap: "6px" }}>
                      {mode === "seller" ? <User size={14} /> : <Store size={14} />}
                      <span>{title}</span>
                    </strong>
                    {conv.unreadCount > 0 && (
                      <span
                        style={{
                          background: "#e11d48",
                          color: "#fff",
                          fontSize: "11px",
                          fontWeight: 700,
                          padding: "1px 6px",
                          borderRadius: "999px",
                        }}
                      >
                        {conv.unreadCount}
                      </span>
                    )}
                  </div>
                  <div
                    style={{
                      fontSize: "12px",
                      color: "var(--color-muted)",
                      whiteSpace: "nowrap",
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                    }}
                  >
                    {conv.lastMessagePreview || "Bắt đầu cuộc trò chuyện..."}
                  </div>
                  <div style={{ fontSize: "11px", color: "#94a3b8" }}>
                    {formatDate(conv.lastMessageAt)}
                  </div>
                </button>
              );
            })
          )}
        </div>
      </aside>

      {/* Khung chat */}
      <div style={{ display: "flex", flexDirection: "column", minWidth: 0, background: "#fff" }}>
        {!activeConversation ? (
          <div style={{ flex: 1, display: "flex", alignItems: "center", justifyContent: "center", padding: "24px" }}>
            <EmptyState
              icon={<MessageCircle size={36} />}
              title="Chọn một cuộc hội thoại"
              description="Tin nhắn được đồng bộ trực tiếp giữa Khách hàng và Gian hàng qua SignalR."
            />
          </div>
        ) : (
          <>
            <div
              style={{
                padding: "14px 18px",
                borderBottom: "1px solid var(--color-border)",
                display: "flex",
                justifyContent: "space-between",
                alignItems: "center",
              }}
            >
              <div>
                <div style={{ fontWeight: 700, fontSize: "15px" }}>
                  {mode === "seller" ? activeConversation.customerName : activeConversation.shopName}
                </div>
                <div style={{ fontSize: "12px", color: "var(--color-muted)" }}>
                  {mode === "seller" ? `Gian hàng: ${activeConversation.shopName}` : "Trò chuyện trực tiếp với Người bán"}
                </div>
              </div>
            </div>

            <div
              style={{
                flex: 1,
                overflowY: "auto",
                padding: "16px 18px",
                display: "flex",
                flexDirection: "column",
                gap: "10px",
                maxHeight: "430px",
              }}
            >
              {messagesQuery.isLoading ? (
                <Skeleton lines={4} height={22} gap={10} />
              ) : liveMessages.length === 0 ? (
                <div style={{ textAlign: "center", color: "var(--color-muted)", fontSize: "13px", marginTop: "32px" }}>
                  Chưa có tin nhắn nào. Hãy gửi lời chào đầu tiên!
                </div>
              ) : (
                liveMessages.map((msg) => {
                  const isMine = msg.senderUserId === currentUserId;
                  return (
                    <div
                      key={msg.messageId}
                      style={{
                        alignSelf: isMine ? "flex-end" : "flex-start",
                        maxWidth: "72%",
                        display: "flex",
                        flexDirection: "column",
                        alignItems: isMine ? "flex-end" : "flex-start",
                      }}
                    >
                      <div
                        style={{
                          padding: "10px 14px",
                          borderRadius: "12px",
                          background: isMine ? "var(--color-primary)" : "#f1f5f9",
                          color: isMine ? "#fff" : "var(--color-dark)",
                          fontSize: "14px",
                          lineHeight: 1.5,
                          whiteSpace: "pre-wrap",
                          wordBreak: "break-word",
                        }}
                      >
                        {msg.content}
                      </div>
                      <div style={{ fontSize: "11px", color: "#94a3b8", marginTop: "3px" }}>
                        {msg.senderName} · {formatDate(msg.createdAt)}
                      </div>
                    </div>
                  );
                })
              )}
              <div ref={messagesEndRef} />
            </div>

            <form
              onSubmit={handleSend}
              style={{
                padding: "12px 16px",
                borderTop: "1px solid var(--color-border)",
                display: "flex",
                gap: "10px",
              }}
            >
              <Input
                value={draft}
                maxLength={2000}
                onChange={(e) => setDraft(e.target.value)}
                placeholder="Nhập tin nhắn và nhấn Enter để gửi..."
              />
              <Button type="submit" variant="primary" leftIcon={<Send size={15} />} loading={sendMutation.isPending}>
                Gửi
              </Button>
            </form>
          </>
        )}
      </div>
    </div>
  );
};
