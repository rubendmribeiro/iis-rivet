# IIS Rivet

Aplicação de ambiente de trabalho para administrar o IIS local. Usa C#, .NET 10, WPF, Microsoft.Web.Administration e o Agendador de Tarefas do Windows.

**Idiomas** · Português (Portugal), English, Español, Français, Deutsch e Italiano.

**Temas** · Escuro, OLED e Claro.

[Descarregar a release para Windows x64](https://github.com/rubendmribeiro/iis-rivet/releases/latest)

![Lista de sites em modo de demonstração](docs/sites.png)

## Utilizar

1. Confirme que a máquina tem IIS completo e [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). Em Windows Server, a aplicação precisa da experiência de ambiente de trabalho.
2. Abra `IISRivet.exe` e aceite o pedido UAC. O executável é portátil e não tem assinatura digital.
3. Use **Sites** para criar ou editar sites e bindings HTTP/HTTPS. Clique no nome do site ou em **…** para abrir a configuração, as variáveis e os crons. Use **Application Pools** para criar, iniciar, parar ou reciclar pools.

As variáveis são gravadas no application pool, mesmo ao editá-las no painel do site. Se vários sites usam o pool, partilham as variáveis. A interface oculta os valores até os revelar. Recicle o pool para aplicar as variáveis aos processos ativos.

O comando de iniciar ou parar verifica o estado observado no IIS e atualiza o ponto de estado. Ao reciclar um pool com processos ativos, a aplicação procura um novo processo. Se o estado final não puder ser confirmado, comunica o resultado da verificação.

## Agendar um pedido HTTP

1. Abra um site e escolha **Cron > Novo cron**.
2. Preencha o URL completo, por exemplo `https://site.exemplo.test/jobs/run`. Escolha GET ou POST.
3. Defina uma frequência diária, semanal ou de 1 a 1440 minutos.
4. Se o endpoint exigir um token, ative **Usar token de variável de máquina**. Preencha o nome do cabeçalho, por exemplo `X-Job-Token`, e a variável de ambiente de máquina, por exemplo `SITE_JOB_TOKEN`. A tarefa lê o valor da variável ao executar.

O Agendador guarda as tarefas em **IIS Rivet** e executa-as com a app fechada. **Serviço Local** não precisa de uma sessão iniciada. **Utilizador atual** requer sessão iniciada. O cron aguarda uma resposta 2xx, usa a confiança HTTPS do Windows e não segue redirecionamentos. O último resultado aparece no separador Cron. Se remover um site pelo IIS Manager, remova também os crons desse site no Agendador.

## Compilar

Em Windows com o .NET SDK 10 ou superior, a partir da raiz:

```powershell
dotnet build .\src\IISRivet\IISRivet.csproj -c Release
dotnet publish .\src\IISRivet\IISRivet.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o .\publish
```

Para experimentar com dados de demonstração depois de compilar:

```powershell
dotnet .\src\IISRivet\bin\Release\net10.0-windows\IISRivet.dll --demo
```

O modo de demonstração usa dados em memória. O código da aplicação usa a [licença MIT](LICENSE). Os [Heroicons](https://github.com/tailwindlabs/heroicons) mantêm a respetiva [licença MIT](src/IISRivet/Assets/Heroicons-LICENSE.txt).

## Atualizações

A aplicação consulta a última release estável no GitHub ao abrir e quando se pede uma verificação em **Definições > Atualizações**. O ícone verde na barra superior indica uma versão mais recente. **Descarregar** permite escolher o ficheiro de destino e verifica o SHA-256 publicado pelo GitHub. Feche a versão anterior e abra o novo executável quando estiver pronto.

O workflow de publicação compila e publica o executável Windows x64 a partir de uma tag `vMAJOR.MINOR.PATCH`. A versão gravada no executável vem da tag.
