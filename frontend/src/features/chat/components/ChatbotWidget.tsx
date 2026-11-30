import React, { useEffect, useRef, useState } from "react";
import { MessageCircle, Send, Sparkles, Trash2, X } from "lucide-react";
import { ChatProductCard } from "@/features/chat/components/ChatProductCard";
import { aiService } from "@/services/ai.service";
import type { ChatHistoryTurn, ChatProductCardDto } from "@/types/ai";
import { getErrorMessage } from "@/utils/errorHandler";

interface ChatMessageItem {
  id: string;
  role: "user" | "assistant";
  content: string;
  products?: ChatProductCardDto[];
  quickReplies?: string[];
  isError?: boolean;
}

const STORAGE_KEY = "ew_storefront_chat_messages_v1";

const WELCOME_MESSAGE: ChatMessageItem = {
  id: "welcome",
  role: "assistant",
  content:
    "Xin chào! Mình là trợ lý AI của KHO SÀN+. Bạn cần tìm sản phẩm gì hoặc tầm giá bao nhiêu để mình gợi ý các mẫu đang có sẵn trong kho nhé?",
  quickReplies: [
    "Tìm sản phẩm dưới 500k còn hàng",
    "Gợi ý sản phẩm nổi bật",
    "Chính sách đổi trả hàng",
  ],
};

function parseNumericIdSuffix(id: string): number {
  const match = /-(\d+)$/.exec(id);
  return match ? Number(match[1]) : 0;
}

function loadInitialMessages(): ChatMessageItem[] {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY);
    if (!raw) return [WELCOME_MESSAGE];
    const parsed = JSON.parse(raw) as ChatMessageItem[];
    if (!Array.isArray(parsed) || parsed.length === 0) return [WELCOME_MESSAGE];

    const seenIds = new Set<string>();
    let dedupSeq = parsed.reduce((max, item) => Math.max(max, parseNumericIdSuffix(item.id)), 0);

    return parsed.slice(-20).map((item) => {
      if (!item.id || seenIds.has(item.id)) {
        dedupSeq += 1;
        const prefix = item.role === "user" ? "u" : item.isError ? "e" : "b";
        const uniqueId = `${prefix}-${dedupSeq}`;
        seenIds.add(uniqueId);
        return { ...item, id: uniqueId };
      }
      seenIds.add(item.id);
      return item;
    });
  } catch {
    return [WELCOME_MESSAGE];
  }
}

export const ChatbotWidget: React.FC = () => {
  const [open, setOpen] = useState(false);
  const [messages, setMessages] = useState<ChatMessageItem[]>(loadInitialMessages);
  const [input, setInput] = useState("");
  const [sending, setSending] = useState(false);
  const [personalizedActive, setPersonalizedActive] = useState(false);
  const listRef = useRef<HTMLDivElement>(null);
  const nextIdRef = useRef<number>(
    messages.reduce((max, item) => Math.max(max, parseNumericIdSuffix(item.id)), 0) + 1
  );

  const allocateId = (prefix: string) => {
    const id = nextIdRef.current;
    nextIdRef.current += 1;
    return `${prefix}-${id}`;
  };

  useEffect(() => {
    try {
      sessionStorage.setItem(STORAGE_KEY, JSON.stringify(messages.slice(-20)));
    } catch {
      // Bỏ qua nếu trình duyệt chặn sessionStorage
    }
  }, [messages]);

  useEffect(() => {
    if (open && listRef.current) {
      listRef.current.scrollTop = listRef.current.scrollHeight;
    }
  }, [messages, open, sending]);

  const findLastRecommendedIds = (list: ChatMessageItem[]): number[] => {
    for (let i = list.length - 1; i >= 0; i--) {
      const products = list[i].products;
      if (products && products.length > 0) {
        return products.map((p) => p.productId);
      }
    }
    return [];
  };

  const sendMessage = async (textOverride?: string) => {
    const text = (textOverride ?? input).trim();
    if (!text || sending) return;

    const userMsg: ChatMessageItem = {
      id: allocateId("u"),
      role: "user",
      content: text,
    };

    const historyPayload: ChatHistoryTurn[] = messages
      .filter((m) => m.id !== "welcome" && !m.isError)
      .slice(-6)
      .map((m) => ({ role: m.role, content: m.content }));

    const lastRecommendedProductIds = findLastRecommendedIds(messages);

    setMessages((prev) => [...prev, userMsg].slice(-20));
    if (!textOverride) setInput("");
    setSending(true);

    try {
      const res = await aiService.sendStorefrontChat({
        message: text,
        history: historyPayload,
        lastRecommendedProductIds:
          lastRecommendedProductIds.length > 0 ? lastRecommendedProductIds : undefined,
      });

      if (typeof res.isPersonalized === "boolean") {
        setPersonalizedActive(res.isPersonalized);
      }

      const botMsg: ChatMessageItem = {
        id: allocateId("b"),
        role: "assistant",
        content: res.reply,
        products: res.products,
        quickReplies: res.quickReplies,
      };
      setMessages((prev) => [...prev, botMsg].slice(-20));
    } catch (err) {
      const errMsg: ChatMessageItem = {
        id: allocateId("e"),
        role: "assistant",
        content: getErrorMessage(err),
        isError: true,
      };
      setMessages((prev) => [...prev, errMsg].slice(-20));
    } finally {
      setSending(false);
    }
  };

  const handleResetChat = () => {
    setMessages([WELCOME_MESSAGE]);
    sessionStorage.removeItem(STORAGE_KEY);
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    void sendMessage();
  };

  return (
    <div
      style={{
        position: "fixed",
        right: "20px",
        bottom: "20px",
        zIndex: 90,
        fontFamily: "var(--font-sans)",
      }}
    >
      {open && (
        <section
          aria-label="Trợ lý mua sắm AI"
          style={{
            width: "min(390px, calc(100vw - 32px))",
            height: "min(560px, calc(100vh - 110px))",
            background: "#ffffff",
            borderRadius: "16px",
            boxShadow: "0 20px 50px rgba(15, 23, 42, 0.22)",
            border: "1px solid #e2e8f0",
            display: "flex",
            flexDirection: "column",
            overflow: "hidden",
            marginBottom: "12px",
          }}
        >
          <header
            style={{
              background: "linear-gradient(135deg, #065f46 0%, #047857 100%)",
              color: "#ffffff",
              padding: "12px 14px",
              display: "flex",
              alignItems: "center",
              justifyContent: "space-between",
              gap: "8px",
            }}
          >
            <div style={{ display: "flex", alignItems: "center", gap: "8px" }}>
              <Sparkles size={18} />
              <div>
                <div style={{ fontWeight: 700, fontSize: "0.94rem", lineHeight: 1.2 }}>
                  Trợ lý AI KHO SÀN+
                </div>
                <div style={{ fontSize: "0.74rem", opacity: 0.88 }}>
                  {personalizedActive
                    ? "Cá nhân hóa theo sở thích · Tồn kho thực tế"
                    : "Tư vấn sản phẩm thật · Kiểm tra tồn kho trực tiếp"}
                </div>
              </div>
            </div>

            <div style={{ display: "flex", alignItems: "center", gap: "4px" }}>
              <button
                type="button"
                title="Xóa cuộc trò chuyện"
                aria-label="Xóa cuộc trò chuyện"
                onClick={handleResetChat}
                style={{
                  background: "rgba(255,255,255,0.14)",
                  border: "none",
                  color: "#ffffff",
                  width: "30px",
                  height: "30px",
                  borderRadius: "8px",
                  cursor: "pointer",
                  display: "inline-flex",
                  alignItems: "center",
                  justifyContent: "center",
                }}
              >
                <Trash2 size={15} />
              </button>
              <button
                type="button"
                aria-label="Đóng khung chat"
                onClick={() => setOpen(false)}
                style={{
                  background: "rgba(255,255,255,0.14)",
                  border: "none",
                  color: "#ffffff",
                  width: "30px",
                  height: "30px",
                  borderRadius: "8px",
                  cursor: "pointer",
                  display: "inline-flex",
                  alignItems: "center",
                  justifyContent: "center",
                }}
              >
                <X size={16} />
              </button>
            </div>
          </header>

          <div
            ref={listRef}
            style={{
              flex: 1,
              overflowY: "auto",
              padding: "12px",
              background: "#f8fafc",
              display: "flex",
              flexDirection: "column",
              gap: "12px",
            }}
          >
            {messages.map((msg) => {
              const isUser = msg.role === "user";
              return (
                <div
                  key={msg.id}
                  style={{
                    display: "flex",
                    flexDirection: "column",
                    alignItems: isUser ? "flex-end" : "flex-start",
                    gap: "8px",
                  }}
                >
                  <div
                    style={{
                      maxWidth: "88%",
                      padding: "9px 12px",
                      borderRadius: isUser ? "14px 14px 4px 14px" : "14px 14px 14px 4px",
                      background: isUser
                        ? "#059669"
                        : msg.isError
                        ? "#fef2f2"
                        : "#ffffff",
                      color: isUser
                        ? "#ffffff"
                        : msg.isError
                        ? "#991b1b"
                        : "#0f172a",
                      border: isUser
                        ? "none"
                        : msg.isError
                        ? "1px solid #fecaca"
                        : "1px solid #e2e8f0",
                      fontSize: "0.86rem",
                      lineHeight: 1.48,
                      whiteSpace: "pre-wrap",
                      wordBreak: "break-word",
                    }}
                  >
                    {msg.content}
                  </div>

                  {msg.products && msg.products.length > 0 && (
                    <div
                      style={{
                        width: "100%",
                        display: "flex",
                        flexDirection: "column",
                        gap: "6px",
                      }}
                    >
                      {msg.products.map((product) => (
                        <ChatProductCard key={product.productId} product={product} />
                      ))}
                    </div>
                  )}

                  {msg.quickReplies && msg.quickReplies.length > 0 && (
                    <div style={{ display: "flex", flexWrap: "wrap", gap: "6px" }}>
                      {msg.quickReplies.map((qr, idx) => (
                        <button
                          key={idx}
                          type="button"
                          disabled={sending}
                          onClick={() => void sendMessage(qr)}
                          style={{
                            border: "1px solid #bbf7d0",
                            background: "#ecfdf5",
                            color: "#047857",
                            borderRadius: "999px",
                            padding: "4px 10px",
                            fontSize: "0.77rem",
                            fontWeight: 600,
                            cursor: sending ? "not-allowed" : "pointer",
                          }}
                        >
                          {qr}
                        </button>
                      ))}
                    </div>
                  )}
                </div>
              );
            })}

            {sending && (
              <div
                style={{
                  alignSelf: "flex-start",
                  padding: "8px 12px",
                  borderRadius: "12px",
                  background: "#ffffff",
                  border: "1px solid #e2e8f0",
                  fontSize: "0.82rem",
                  color: "#64748b",
                }}
              >
                Trợ lý AI đang tìm sản phẩm trong kho...
              </div>
            )}
          </div>

          <form
            onSubmit={handleSubmit}
            style={{
              display: "flex",
              gap: "8px",
              padding: "10px",
              borderTop: "1px solid #e2e8f0",
              background: "#ffffff",
            }}
          >
            <input
              type="text"
              value={input}
              maxLength={500}
              disabled={sending}
              onChange={(e) => setInput(e.target.value)}
              placeholder="Hỏi tìm sản phẩm, giá, tồn kho..."
              style={{
                flex: 1,
                border: "1px solid #cbd5e1",
                borderRadius: "10px",
                padding: "9px 12px",
                fontSize: "0.86rem",
                outline: "none",
              }}
            />
            <button
              type="submit"
              disabled={sending || input.trim().length === 0}
              aria-label="Gửi tin nhắn"
              style={{
                background: "#059669",
                color: "#ffffff",
                border: "none",
                borderRadius: "10px",
                width: "40px",
                height: "38px",
                cursor: sending || input.trim().length === 0 ? "not-allowed" : "pointer",
                opacity: sending || input.trim().length === 0 ? 0.55 : 1,
                display: "inline-flex",
                alignItems: "center",
                justifyContent: "center",
              }}
            >
              <Send size={16} />
            </button>
          </form>
        </section>
      )}

      <button
        type="button"
        aria-label={open ? "Ẩn trợ lý mua sắm AI" : "Mở trợ lý mua sắm AI"}
        onClick={() => setOpen((prev) => !prev)}
        style={{
          marginLeft: "auto",
          display: "inline-flex",
          alignItems: "center",
          gap: "8px",
          padding: "12px 16px",
          borderRadius: "999px",
          border: "none",
          background: "linear-gradient(135deg, #059669 0%, #047857 100%)",
          color: "#ffffff",
          fontWeight: 700,
          fontSize: "0.88rem",
          boxShadow: "0 10px 26px rgba(5, 150, 105, 0.35)",
          cursor: "pointer",
        }}
      >
        {open ? <X size={18} /> : <MessageCircle size={18} />}
        <span>{open ? "Đóng trợ lý" : "Trợ lý AI"}</span>
      </button>
    </div>
  );
};
