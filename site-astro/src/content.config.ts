// Conteúdo em Markdown: as notas de cada versão (novidades) e os textos legais, em pt e en.
// Nova versão do Audial = um arquivo novo em src/content/novidades/pt/ e outro em src/content/novidades/en/.
import { defineCollection, z } from "astro:content";
import { glob } from "astro/loaders";

const novidades = defineCollection({
  loader: glob({ pattern: "**/*.md", base: "./src/content/novidades" }),
  schema: z.object({
    versao: z.string(),
    titulo: z.string(),
    data: z.coerce.date(),
    ordem: z.number(), // maior = mais nova (o "1.0.10" não ordena certo como texto)
  }),
});

const legal = defineCollection({
  loader: glob({ pattern: "**/*.md", base: "./src/content/legal" }),
  schema: z.object({
    titulo: z.string(),
    descricao: z.string(),
    atualizada: z.string(),
    notaIdioma: z.string().optional(),
  }),
});

export const collections = { novidades, legal };
