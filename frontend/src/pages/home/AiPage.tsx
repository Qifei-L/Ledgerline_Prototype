import { useEffect } from "react";
import { useParams, useSearchParams } from "react-router-dom";
import { useSession } from "../../session";
import { AiPanel } from "./AiPanel";

export function AiPage() {
  const { book = "" } = useParams();
  const [params, setParams] = useSearchParams();
  const { setActiveBook } = useSession();

  useEffect(() => {
    setActiveBook(book);
    document.title = `Assistant · ${book}`;
  }, [book, setActiveBook]);

  return (
    <AiPanel
      book={book}
      screen={null}
      prompt={null}
      page
      initialChat={params.get("chat")}
      onChatChange={(id) => setParams(id ? { chat: id } : {}, { replace: true })}
    />
  );
}
