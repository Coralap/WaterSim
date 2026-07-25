using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class RadixSort : MonoBehaviour
{
    public ComputeShader computeShader;
    ComputeBuffer inputBuffer;
    ComputeBuffer outputBuffer;

    ComputeBuffer countPerGroupBuffer;

    int groupCount;

    int CountKernel;
    int PrefixKernel;
    int ScatterKernel;


    int exponentID;
    int lenID;
    int totalZerosID;
    int InputArrID;
    int OutputArrID;
    int CountPerGroupID;
    public List<int> nums;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        if (nums == null || nums.Count == 0) return;

        inputBuffer = new ComputeBuffer(nums.Count, sizeof(int));
        outputBuffer = new ComputeBuffer(nums.Count, sizeof(int));
        groupCount = Mathf.CeilToInt((float)nums.Count / 64);
        countPerGroupBuffer = new ComputeBuffer(groupCount, sizeof(int));

        int[] arr = nums.ToArray();
        inputBuffer.SetData(arr);

        CountKernel = computeShader.FindKernel("Count");
        PrefixKernel = computeShader.FindKernel("PrefixSum");
        ScatterKernel = computeShader.FindKernel("Scatter");

        exponentID = Shader.PropertyToID("_exponent");
        lenID = Shader.PropertyToID("_len");
        totalZerosID = Shader.PropertyToID("_totalZeros");
        InputArrID = Shader.PropertyToID("InputArr");
        OutputArrID = Shader.PropertyToID("OutputArr");
        CountPerGroupID = Shader.PropertyToID("CountPerGroup");

        ComputeRadixSort(arr);

        foreach(int i in arr)
            Debug.Log(i);
    }

void ComputeRadixSort(int[] arr)
{
    ComputeBuffer currentInput = inputBuffer;
    ComputeBuffer currentOutput = outputBuffer;
    
    computeShader.SetInt(lenID, nums.Count);
    
    int maxVal = nums.Max();
    int exp = 1;

    int lastIndex = groupCount - 1;
    int[] tempRead = new int[1];

    while (exp > 0 && (maxVal / exp) > 0)
    {
        computeShader.SetInt(exponentID, exp);

        // Count Kernel
        computeShader.SetBuffer(CountKernel, InputArrID, currentInput);
        computeShader.SetBuffer(CountKernel, CountPerGroupID, countPerGroupBuffer);
        computeShader.Dispatch(CountKernel, groupCount, 1, 1);

        // Prefix Kernel
        int prefixGroups = Mathf.CeilToInt((float)groupCount / 128f);

        // raw count before prefix sum
        countPerGroupBuffer.GetData(tempRead, 0, lastIndex, 1);
        int lastBlockRawCount = tempRead[0];

        computeShader.SetBuffer(PrefixKernel, CountPerGroupID, countPerGroupBuffer);
        computeShader.Dispatch(PrefixKernel, prefixGroups, 1, 1);

        // Read prefix offset after dispatch
        countPerGroupBuffer.GetData(tempRead, 0, lastIndex, 1);
        int lastBlockPrefixOffset = tempRead[0];

        int totalZeros = lastBlockPrefixOffset + lastBlockRawCount;
        computeShader.SetInt(totalZerosID, totalZeros);

        // Scatter Kernel
        computeShader.SetBuffer(ScatterKernel, InputArrID, currentInput);
        computeShader.SetBuffer(ScatterKernel, OutputArrID, currentOutput);
        computeShader.SetBuffer(ScatterKernel, CountPerGroupID, countPerGroupBuffer);
        computeShader.Dispatch(ScatterKernel, groupCount, 1, 1);

        // Swap buffers for next pass
        (currentOutput, currentInput) = (currentInput, currentOutput);

        
        exp <<= 1;
    }


    currentInput.GetData(arr);

    // release buffers
    inputBuffer.Release();
    outputBuffer.Release();
    countPerGroupBuffer.Release();
}
    // Update is called once per frame
    void Update()
    {
        
    }
    
    public int[] CountSortByDigit(int[] arr, int exp)
    {
        int len = arr.Length;
        if(len ==0)
            return null;
        int[] counts = {0,0};
        int[] output = new int[len]; 
        for(int i =0; i < len; i++)
        {
            int curDig = (arr[i] / exp) %2;
            counts[curDig] += 1;
        }
        int prefix_sum = 0;
        for(int i =0; i<2; i++)
        {
            prefix_sum+=counts[i];
            counts[i] = prefix_sum;
        }
        for(int i = len - 1; i > -1; i--)
        {
            int d = (arr[i] / exp) %2;

            int a = arr[i];
            int b = counts[d]-1;
            output[b] = a;
            counts[d]-=1;



        }
        return output;

    }


    public void Radix(ref int[] arr)
    {
        int max = nums.Max();    
        int exp =1;
        while(max/exp > 0)
        {
            arr = CountSortByDigit(arr,exp);
            exp*=2;
        }
    }
}
